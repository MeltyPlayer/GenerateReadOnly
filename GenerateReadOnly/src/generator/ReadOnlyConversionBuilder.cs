using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using readOnly.util.symbols;

namespace readOnly.generator;

internal sealed class RoConversionResult(
    string expression,
    bool hasError,
    string? sourceTypeName = null,
    string? targetTypeName = null) {
  public string Expression { get; } = expression;
  public bool HasError { get; } = hasError;
  public string? SourceTypeName { get; } = sourceTypeName;
  public string? TargetTypeName { get; } = targetTypeName;
}

internal static class ReadOnlyConversionBuilder {
  private const string ADAPTERS_TYPE = "global::readOnly.runtime.ReadOnlyAdapters";

  public static RoConversionResult BuildConversion(
      ITypeSymbol sourceContainerSymbol,
      ISymbol? symbolForAttributeChecks,
      ITypeSymbol typeSymbol,
      string expression,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      RefKind returnRefKind = RefKind.None) {
    if (returnRefKind != RefKind.None) {
      if (TypeChangesUnderReadOnly_(
              typeSymbol,
              symbolForAttributeChecks,
              semanticModel.Compilation)) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      return new RoConversionResult($"ref {expression}", false);
    }

    var depth = 0;
    return BuildCore_(
        sourceContainerSymbol,
        symbolForAttributeChecks,
        typeSymbol,
        expression,
        isTopLevel: true,
        semanticModel,
        syntax,
        ref depth);
  }

  private static RoConversionResult BuildCore_(
      ITypeSymbol sourceContainerSymbol,
      ISymbol? symbolForAttributeChecks,
      ITypeSymbol typeSymbol,
      string expression,
      bool isTopLevel,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      ref int depth) {
    if (symbolForAttributeChecks?.HasAttribute<KeepMutableTypeAttribute>() ==
        true ||
        typeSymbol.HasAttribute<KeepMutableTypeAttribute>()) {
      return new RoConversionResult(expression, false);
    }

    // 1. Nullable<T>
    if (typeSymbol.IsType(typeof(Nullable<>))) {
      var namedNullable = (INamedTypeSymbol) typeSymbol;
      var innerType = namedNullable.TypeArguments[0];
      if (!TypeChangesUnderReadOnly_(
              innerType,
              namedNullable.TypeParameters[0],
              semanticModel.Compilation)) {
        return new RoConversionResult(expression, false);
      }

      var varName = $"__ro_v{depth++}";
      var innerConversion = BuildCore_(
          sourceContainerSymbol,
          namedNullable.TypeParameters[0],
          innerType,
          varName,
          isTopLevel: false,
          semanticModel,
          syntax,
          ref depth);

      if (innerConversion.HasError) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      var nullableTargetType = sourceContainerSymbol
          .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
              typeSymbol,
              semanticModel,
              syntax,
              symbolForAttributeChecks);
      return new RoConversionResult(
          $"{expression} is {{ }} {varName} ? ({nullableTargetType}) {innerConversion.Expression} : null",
          false);
    }

    // 2. Nullable reference annotation (T?)
    if (typeSymbol.NullableAnnotation == NullableAnnotation.Annotated &&
        typeSymbol is not ITypeParameterSymbol) {
      var nonNullable =
          typeSymbol.WithNullableAnnotation(NullableAnnotation.None);
      if (!TypeChangesUnderReadOnly_(nonNullable, null, semanticModel.Compilation)) {
        return new RoConversionResult(expression, false);
      }

      // If non-nullable conversion uses an implicit conversion (like Foo? -> IReadOnlyFoo?),
      // the nullable reference type converts implicitly too.
      if (IsImplicitlyConvertibleToReadOnly_(
              nonNullable,
              null,
              semanticModel.Compilation)) {
        return new RoConversionResult(expression, false);
      }

      // If it can use a direct covariant cast, preserve nullable annotation.
      if (CanCovariantlyCast_(nonNullable, null, semanticModel.Compilation)) {
        var targetNullableType = sourceContainerSymbol
            .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                typeSymbol,
                semanticModel,
                syntax,
                symbolForAttributeChecks);
        return new RoConversionResult(
            $"({targetNullableType})(object?) {expression}",
            false);
      }

      var varName = $"__ro_v{depth++}";
      var innerConversion = BuildCore_(
          sourceContainerSymbol,
          null,
          nonNullable,
          varName,
          isTopLevel: false,
          semanticModel,
          syntax,
          ref depth);

      if (innerConversion.HasError) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      return new RoConversionResult(
          $"{expression} is {{ }} {varName} ? {innerConversion.Expression} : null",
          false);
    }

    // 3. ValueTuple
    if (typeSymbol.IsTuple(out var tupleElements)) {
      var elements = tupleElements.ToArray();
      if (!elements.Any(e => TypeChangesUnderReadOnly_(
              e.Type,
              null,
              semanticModel.Compilation))) {
        return new RoConversionResult(expression, false);
      }

      var tupleVar = $"__ro_t{depth++}";
      var convertedItems = new string[elements.Length];
      for (var i = 0; i < elements.Length; ++i) {
        var elemType = elements[i].Type;
        var itemAccess = $"{tupleVar}.Item{1 + i}";
        var elemConversion = BuildCore_(
            sourceContainerSymbol,
            null,
            elemType,
            itemAccess,
            isTopLevel: false,
            semanticModel,
            syntax,
            ref depth);
        if (elemConversion.HasError) {
          return CreateError_(
              sourceContainerSymbol,
              symbolForAttributeChecks,
              typeSymbol,
              expression,
              semanticModel,
              syntax);
        }

        // Ensure explicit target type on each element so `var` tuple inference
        // matches the exact target tuple element type.
        if (TypeChangesUnderReadOnly_(
                elemType,
                null,
                semanticModel.Compilation) &&
            elemConversion.Expression == itemAccess) {
          var elemTargetType = sourceContainerSymbol
              .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                  elemType,
                  semanticModel,
                  syntax);
          convertedItems[i] = $"({elemTargetType}) {itemAccess}";
        } else {
          convertedItems[i] = elemConversion.Expression;
        }
      }

      return new RoConversionResult(
          $"{expression} is var {tupleVar} ? ({string.Join(", ", convertedItems)}) : default",
          false);
    }

    // 3b. KeyValuePair<TKey, TValue>
    if (typeSymbol.IsType(typeof(KeyValuePair<,>))) {
      var kvp = (INamedTypeSymbol) typeSymbol;
      var keyType = kvp.TypeArguments[0];
      var valType = kvp.TypeArguments[1];
      if (!TypeChangesUnderReadOnly_(keyType, null, semanticModel.Compilation) &&
          !TypeChangesUnderReadOnly_(valType, null, semanticModel.Compilation)) {
        return new RoConversionResult(expression, false);
      }

      var kvVar = $"__ro_kv{depth++}";
      var keyConv = BuildCore_(
          sourceContainerSymbol,
          null,
          keyType,
          $"{kvVar}.Key",
          isTopLevel: false,
          semanticModel,
          syntax,
          ref depth);
      var valConv = BuildCore_(
          sourceContainerSymbol,
          null,
          valType,
          $"{kvVar}.Value",
          isTopLevel: false,
          semanticModel,
          syntax,
          ref depth);
      if (keyConv.HasError || valConv.HasError) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      var targetKvpType = sourceContainerSymbol
          .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
              typeSymbol,
              semanticModel,
              syntax,
              symbolForAttributeChecks);
      var keyExpr = FormatKvpPart_(sourceContainerSymbol, keyType, $"{kvVar}.Key", keyConv.Expression, semanticModel, syntax);
      var valExpr = FormatKvpPart_(sourceContainerSymbol, valType, $"{kvVar}.Value", valConv.Expression, semanticModel, syntax);
      return new RoConversionResult(
          $"{expression} is var {kvVar} ? new {targetKvpType}({keyExpr}, {valExpr}) : default",
          false);
    }

    // 4. Arrays
    if (typeSymbol is IArrayTypeSymbol arraySymbol) {
      var elemType = arraySymbol.ElementType;
      if (!TypeChangesUnderReadOnly_(elemType, null, semanticModel.Compilation)) {
        return new RoConversionResult(expression, false);
      }

      if (elemType.IsReferenceType &&
          CanCovariantlyCastOrImplicit_(elemType, semanticModel.Compilation)) {
        // Reference-type array covariance is implicit in C# (e.g. Foo[] -> IReadOnlyFoo[]).
        return new RoConversionResult(expression, false);
      }

      if (arraySymbol.Rank != 1) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      var paramName = $"__ro_x{depth++}";
      var elemConversion = BuildCore_(
          sourceContainerSymbol,
          null,
          elemType,
          paramName,
          isTopLevel: false,
          semanticModel,
          syntax,
          ref depth);
      if (elemConversion.HasError) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      var srcElemName = sourceContainerSymbol
          .GetQualifiedNameAndGenericsFromCurrentSymbol(
              elemType,
              semanticModel,
              syntax);
      var tgtElemName = sourceContainerSymbol
          .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
              elemType,
              semanticModel,
              syntax);
      var lambdaBody = elemConversion.Expression == paramName
          ? $"({tgtElemName}) {paramName}"
          : elemConversion.Expression;

      return new RoConversionResult(
          $"{ADAPTERS_TYPE}.ConvertArray<{srcElemName}, {tgtElemName}>({expression}, {paramName} => {lambdaBody})",
          false);
    }

    // 5. Span<T> / Memory<T>
    if (typeSymbol.IsType(typeof(Memory<>)) || typeSymbol.IsType(typeof(Span<>))) {
      var named = (INamedTypeSymbol) typeSymbol;
      if (TypeChangesUnderReadOnly_(
              named.TypeArguments[0],
              null,
              semanticModel.Compilation)) {
        return CreateError_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            typeSymbol,
            expression,
            semanticModel,
            syntax);
      }

      if (!isTopLevel) {
        var roSpanOrMem = sourceContainerSymbol
            .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                typeSymbol,
                semanticModel,
                syntax,
                symbolForAttributeChecks);
        return new RoConversionResult($"({roSpanOrMem}) {expression}", false);
      }

      return new RoConversionResult(expression, false);
    }

    // 6. Built-in collections (List<T>, IList<T>, ICollection<T>, ISet<T>, HashSet<T>, SortedSet<T>, Dictionary<K, V>, IDictionary<K, V>)
    if (typeSymbol.HasBuiltInReadOnlyType(out _, out _, semanticModel.Compilation)) {
      var named = (INamedTypeSymbol) typeSymbol;
      if (named.IsType(typeof(Dictionary<,>)) ||
          named.IsType(typeof(IDictionary<,>))) {
        return BuildDictionaryConversion_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            named,
            expression,
            isReadOnlyInterface: false,
            semanticModel,
            syntax,
            ref depth);
      }

      if (named.IsType(typeof(ISet<>)) ||
          named.IsType(typeof(HashSet<>)) ||
          named.IsType(typeof(SortedSet<>))) {
        var setElem = named.TypeArguments[0];
        if (!TypeChangesUnderReadOnly_(setElem, null, semanticModel.Compilation) &&
            (named.IsType(typeof(HashSet<>)) ||
             named.IsType(typeof(SortedSet<>)))) {
          var roType = sourceContainerSymbol
              .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                  typeSymbol,
                  semanticModel,
                  syntax,
                  symbolForAttributeChecks);
          return new RoConversionResult($"({roType})(object) {expression}", false);
        }

        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            setElem,
            expression,
            "WrapSet",
            semanticModel,
            syntax,
            ref depth);
      }

      // List<T>, IList<T>, ICollection<T>
      var elemType = named.TypeArguments[0];
      var isList = named.IsType(typeof(List<>)) || named.IsType(typeof(IList<>));
      if (!TypeChangesUnderReadOnly_(elemType, null, semanticModel.Compilation) ||
          (elemType.IsReferenceType && CanCovariantlyCastOrImplicit_(elemType, semanticModel.Compilation))) {
        var roType = sourceContainerSymbol
            .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                typeSymbol,
                semanticModel,
                syntax,
                symbolForAttributeChecks);
        return new RoConversionResult($"({roType})(object) {expression}", false);
      }

      return BuildSequenceAdapterConversion_(
          sourceContainerSymbol,
          elemType,
          expression,
          isList ? "WrapList" : "WrapCollection",
          semanticModel,
          syntax,
          ref depth);
    }

    // 7. Existing read-only collections (IReadOnlyDictionary, IReadOnlySet, IReadOnlyList, IReadOnlyCollection, IEnumerable)
    if (typeSymbol is INamedTypeSymbol { IsGenericType: true } genericType) {
      if (genericType.IsType(typeof(IReadOnlyDictionary<,>))) {
        return BuildDictionaryConversion_(
            sourceContainerSymbol,
            symbolForAttributeChecks,
            genericType,
            expression,
            isReadOnlyInterface: true,
            semanticModel,
            syntax,
            ref depth);
      }

      if (genericType.GetCorrectGenericTypeName_() == "System.Collections.Generic.IReadOnlySet") {
        var setElem = genericType.TypeArguments[0];
        if (!TypeChangesUnderReadOnly_(setElem, null, semanticModel.Compilation)) {
          return new RoConversionResult(expression, false);
        }

        if (!ReadOnlyTypeGeneratorUtil.SupportsReadOnlySetAdapter(
                semanticModel.Compilation)) {
          return CreateError_(
              sourceContainerSymbol,
              symbolForAttributeChecks,
              typeSymbol,
              expression,
              semanticModel,
              syntax);
        }

        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            setElem,
            expression,
            "WrapReadOnlySet",
            semanticModel,
            syntax,
            ref depth);
      }

      if (genericType.GetCorrectGenericTypeName_() == "System.Collections.Generic.IAsyncEnumerable") {
        var elemType = genericType.TypeArguments[0];
        if (!TypeChangesUnderReadOnly_(elemType, null, semanticModel.Compilation)) {
          return new RoConversionResult(expression, false);
        }

        if (elemType.IsReferenceType &&
            CanCovariantlyCastOrImplicit_(elemType, semanticModel.Compilation)) {
          var roType = sourceContainerSymbol
              .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                  typeSymbol,
                  semanticModel,
                  syntax,
                  symbolForAttributeChecks);
          return new RoConversionResult(
              $"({roType})(object) {expression}",
              false);
        }

        if (!ReadOnlyTypeGeneratorUtil.SupportsAsyncEnumerableAdapter(
                semanticModel.Compilation)) {
          return CreateError_(
              sourceContainerSymbol,
              symbolForAttributeChecks,
              typeSymbol,
              expression,
              semanticModel,
              syntax);
        }

        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            elemType,
            expression,
            "WrapAsyncEnumerable",
            semanticModel,
            syntax,
            ref depth);
      }

      if (genericType.IsType(typeof(IReadOnlyList<>)) ||
          genericType.IsType(typeof(IReadOnlyCollection<>)) ||
          genericType.IsType(typeof(IEnumerable<>))) {
        var elemType = genericType.TypeArguments[0];
        if (!TypeChangesUnderReadOnly_(elemType, null, semanticModel.Compilation)) {
          return new RoConversionResult(expression, false);
        }

        if (elemType.IsReferenceType && CanCovariantlyCastOrImplicit_(elemType, semanticModel.Compilation)) {
          var roType = sourceContainerSymbol
              .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                  typeSymbol,
                  semanticModel,
                  syntax,
                  symbolForAttributeChecks);
          return new RoConversionResult(
              $"({roType})(object) {expression}",
              false);
        }

        var factoryName = genericType.IsType(typeof(IReadOnlyList<>))
            ? "WrapReadOnlyList"
            : genericType.IsType(typeof(IReadOnlyCollection<>))
                ? "WrapReadOnlyCollection"
                : "WrapEnumerable";
        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            elemType,
            expression,
            factoryName,
            semanticModel,
            syntax,
            ref depth);
      }

      // 8. Other generic types (including [GenerateReadOnly] generic interfaces/classes)
      var anyArgChanges = false;
      for (var i = 0; i < genericType.TypeArguments.Length; ++i) {
        if (TypeChangesUnderReadOnly_(
                genericType.TypeArguments[i],
                genericType.TypeParameters[i],
                semanticModel.Compilation)) {
          anyArgChanges = true;
          break;
        }
      }

      if (!anyArgChanges) {
        if (!isTopLevel && genericType.HasAttribute<GenerateReadOnlyAttribute>()) {
          var roSelfType = sourceContainerSymbol
              .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                  genericType,
                  semanticModel,
                  syntax,
                  symbolForAttributeChecks);
          return new RoConversionResult($"({roSelfType}) {expression}", false);
        }

        return new RoConversionResult(expression, false);
      }

      if (CanCovariantlyCastGeneric_(genericType)) {
        var roType = sourceContainerSymbol
            .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                typeSymbol,
                semanticModel,
                syntax,
                symbolForAttributeChecks);
        return new RoConversionResult($"({roType})(object) {expression}", false);
      }

      return CreateError_(
          sourceContainerSymbol,
          symbolForAttributeChecks,
          typeSymbol,
          expression,
          semanticModel,
          syntax);
    }

    // 9. Non-generic [GenerateReadOnly] types (implicit when top-level or reference type,
    // cast explicitly when nested inside e.g. Nullable<MyStruct> or lambda conversion).
    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      if (!isTopLevel) {
        var roType = sourceContainerSymbol
            .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                typeSymbol,
                semanticModel,
                syntax,
                symbolForAttributeChecks);
        return new RoConversionResult($"({roType}) {expression}", false);
      }

      return new RoConversionResult(expression, false);
    }

    return new RoConversionResult(expression, false);
  }

  private static RoConversionResult BuildSequenceAdapterConversion_(
      ITypeSymbol sourceContainerSymbol,
      ITypeSymbol elemType,
      string expression,
      string factoryMethodName,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      ref int depth) {
    var paramName = $"__ro_x{depth++}";
    var elemConversion = BuildCore_(
        sourceContainerSymbol,
        null,
        elemType,
        paramName,
        isTopLevel: false,
        semanticModel,
        syntax,
        ref depth);
    if (elemConversion.HasError) {
      return new RoConversionResult(
          expression,
          true,
          elemConversion.SourceTypeName,
          elemConversion.TargetTypeName);
    }

    var srcElemName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsFromCurrentSymbol(
            elemType,
            semanticModel,
            syntax);
    var tgtElemName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            elemType,
            semanticModel,
            syntax);
    var lambdaBody = elemConversion.Expression == paramName
        ? $"({tgtElemName}) {paramName}"
        : elemConversion.Expression;

    return new RoConversionResult(
        $"{ADAPTERS_TYPE}.{factoryMethodName}<{srcElemName}, {tgtElemName}>({expression}, {paramName} => {lambdaBody})",
        false);
  }

  private static RoConversionResult BuildDictionaryConversion_(
      ITypeSymbol sourceContainerSymbol,
      ISymbol? symbolForAttributeChecks,
      INamedTypeSymbol dictType,
      string expression,
      bool isReadOnlyInterface,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      ref int depth) {
    var keyType = dictType.TypeArguments[0];
    var valType = dictType.TypeArguments[1];
    var keyChanges = TypeChangesUnderReadOnly_(
        keyType,
        null,
        semanticModel.Compilation);
    var valChanges = TypeChangesUnderReadOnly_(
        valType,
        null,
        semanticModel.Compilation);

    if (!keyChanges && !valChanges) {
      if (isReadOnlyInterface) {
        return new RoConversionResult(expression, false);
      }

      var roType = sourceContainerSymbol
          .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
              dictType,
              semanticModel,
              syntax,
              symbolForAttributeChecks);
      return new RoConversionResult($"({roType})(object) {expression}", false);
    }

    var valParam = $"__ro_v{depth++}";
    var valConversion = BuildCore_(
        sourceContainerSymbol,
        null,
        valType,
        valParam,
        isTopLevel: false,
        semanticModel,
        syntax,
        ref depth);
    if (valConversion.HasError) {
      return CreateError_(
          sourceContainerSymbol,
          symbolForAttributeChecks,
          dictType,
          expression,
          semanticModel,
          syntax);
    }

    var srcValName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsFromCurrentSymbol(
            valType,
            semanticModel,
            syntax);
    var tgtValName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            valType,
            semanticModel,
            syntax);
    var valLambdaBody = valConversion.Expression == valParam
        ? $"({tgtValName}) {valParam}"
        : valConversion.Expression;

    var srcKeyName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsFromCurrentSymbol(
            keyType,
            semanticModel,
            syntax);

    if (!keyChanges) {
      var factoryName = isReadOnlyInterface
          ? "WrapReadOnlyDictionary"
          : "WrapDictionary";
      return new RoConversionResult(
          $"{ADAPTERS_TYPE}.{factoryName}<{srcKeyName}, {srcValName}, {tgtValName}>({expression}, {valParam} => {valLambdaBody})",
          false);
    }

    // Key type also changes (e.g., Dictionary<Foo, Bar> -> IReadOnlyDictionary<IReadOnlyFoo, IReadOnlyBar>)
    var keyParam = $"__ro_k{depth++}";
    var keyConversion = BuildCore_(
        sourceContainerSymbol,
        null,
        keyType,
        keyParam,
        isTopLevel: false,
        semanticModel,
        syntax,
        ref depth);
    if (keyConversion.HasError) {
      return CreateError_(
          sourceContainerSymbol,
          symbolForAttributeChecks,
          dictType,
          expression,
          semanticModel,
          syntax);
    }

    var tgtKeyName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            keyType,
            semanticModel,
            syntax);
    var keyLambdaBody = keyConversion.Expression == keyParam
        ? $"({tgtKeyName}) {keyParam}"
        : keyConversion.Expression;

    var withKeyFactory = isReadOnlyInterface
        ? "WrapReadOnlyDictionaryWithKey"
        : "WrapDictionaryWithKey";
    return new RoConversionResult(
        $"{ADAPTERS_TYPE}.{withKeyFactory}<{srcKeyName}, {srcValName}, {tgtKeyName}, {tgtValName}>({expression}, {keyParam} => {keyLambdaBody}, {valParam} => {valLambdaBody})",
        false);
  }

  private static string FormatKvpPart_(
      ITypeSymbol sourceContainerSymbol,
      ITypeSymbol partType,
      string rawAccess,
      string convertedExpr,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    if (TypeChangesUnderReadOnly_(partType, null, semanticModel.Compilation) &&
        convertedExpr == rawAccess) {
      var targetType = sourceContainerSymbol
          .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
              partType,
              semanticModel,
              syntax);
      return $"({targetType}) {rawAccess}";
    }

    return convertedExpr;
  }

  private static RoConversionResult CreateError_(
      ITypeSymbol sourceContainerSymbol,
      ISymbol? symbolForAttributeChecks,
      ITypeSymbol typeSymbol,
      string expression,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    var srcName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsFromCurrentSymbol(
            typeSymbol,
            semanticModel,
            syntax,
            symbolForAttributeChecks);
    var tgtName = sourceContainerSymbol
        .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            typeSymbol,
            semanticModel,
            syntax,
            symbolForAttributeChecks);
    return new RoConversionResult(expression, true, srcName, tgtName);
  }

  public static bool TypeChangesUnderReadOnly_(
      ITypeSymbol typeSymbol,
      ISymbol? symbolForAttributeChecks,
      Compilation? compilation = null) {
    if (symbolForAttributeChecks?.HasAttribute<KeepMutableTypeAttribute>() ==
        true ||
        typeSymbol.HasAttribute<KeepMutableTypeAttribute>()) {
      return false;
    }

    if (typeSymbol.IsType(typeof(Nullable<>))) {
      var named = (INamedTypeSymbol) typeSymbol;
      return TypeChangesUnderReadOnly_(
          named.TypeArguments[0],
          named.TypeParameters[0],
          compilation);
    }

    if (typeSymbol.NullableAnnotation == NullableAnnotation.Annotated &&
        typeSymbol is not ITypeParameterSymbol) {
      return TypeChangesUnderReadOnly_(
          typeSymbol.WithNullableAnnotation(NullableAnnotation.None),
          null,
          compilation);
    }

    if (typeSymbol is IArrayTypeSymbol arrayType) {
      return TypeChangesUnderReadOnly_(arrayType.ElementType, null, compilation);
    }

    if (typeSymbol.IsTuple(out var tupleElements)) {
      return tupleElements.Any(
          e => TypeChangesUnderReadOnly_(e.Type, null, compilation));
    }

    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>() ||
        typeSymbol.HasBuiltInReadOnlyType(out _, out _, compilation)) {
      return true;
    }

    if (typeSymbol is INamedTypeSymbol { IsGenericType: true } genericType) {
      for (var i = 0; i < genericType.TypeArguments.Length; ++i) {
        if (TypeChangesUnderReadOnly_(
                genericType.TypeArguments[i],
                genericType.TypeParameters[i],
                compilation)) {
          return true;
        }
      }
    }

    return false;
  }

  private static string GetCorrectGenericTypeName_(
      this INamedTypeSymbol symbol)
    => $"{symbol.GetFullyQualifiedNamespace()}.{symbol.Name}";

  private static bool IsImplicitlyConvertibleToReadOnly_(
      ITypeSymbol typeSymbol,
      ISymbol? symbolForChecks,
      Compilation? compilation = null) {
    if (symbolForChecks?.HasAttribute<KeepMutableTypeAttribute>() == true ||
        typeSymbol.HasAttribute<KeepMutableTypeAttribute>()) {
      return true;
    }

    if (typeSymbol.HasBuiltInReadOnlyType(out _, out var canImplicitlyConvert, compilation)) {
      var named = (INamedTypeSymbol) typeSymbol;
      return canImplicitlyConvert &&
             !named.TypeArguments.Any(
                 a => TypeChangesUnderReadOnly_(a, null, compilation));
    }

    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      if (!typeSymbol.IsReferenceType) {
        return false;
      }

      if (typeSymbol is INamedTypeSymbol { IsGenericType: true } named) {
        return !named.TypeArguments.Any(
            a => TypeChangesUnderReadOnly_(a, null, compilation));
      }

      return true;
    }

    if (typeSymbol is INamedTypeSymbol { IsGenericType: true } generic) {
      return !generic.TypeArguments.Any(
          a => TypeChangesUnderReadOnly_(a, null, compilation));
    }

    return !TypeChangesUnderReadOnly_(typeSymbol, symbolForChecks, compilation);
  }

  private static bool CanCovariantlyCastOrImplicit_(
      ITypeSymbol typeSymbol,
      Compilation? compilation = null) {
    if (IsImplicitlyConvertibleToReadOnly_(typeSymbol, null, compilation)) {
      return true;
    }

    return CanCovariantlyCast_(typeSymbol, null, compilation);
  }

  private static bool CanCovariantlyCast_(
      ITypeSymbol typeSymbol,
      ISymbol? symbolForChecks,
      Compilation? compilation = null) {
    if (symbolForChecks?.HasAttribute<KeepMutableTypeAttribute>() == true ||
        typeSymbol.HasAttribute<KeepMutableTypeAttribute>()) {
      return typeSymbol.IsReferenceType;
    }

    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      if (!typeSymbol.IsReferenceType) {
        return false;
      }

      if (typeSymbol is INamedTypeSymbol { IsGenericType: true } named) {
        return CanCovariantlyCastGeneric_(named, compilation);
      }

      return true;
    }

    if (typeSymbol is INamedTypeSymbol { IsGenericType: true } generic) {
      if (generic.IsType(typeof(List<>)) ||
          generic.IsType(typeof(IList<>)) ||
          generic.IsType(typeof(ICollection<>)) ||
          generic.IsType(typeof(IReadOnlyList<>)) ||
          generic.IsType(typeof(IReadOnlyCollection<>)) ||
          generic.IsType(typeof(IEnumerable<>)) ||
          generic.GetCorrectGenericTypeName_() == "System.Collections.Generic.IAsyncEnumerable") {
        var arg = generic.TypeArguments[0];
        return !TypeChangesUnderReadOnly_(arg, null, compilation) ||
               (arg.IsReferenceType &&
                CanCovariantlyCastOrImplicit_(arg, compilation));
      }

      return CanCovariantlyCastGeneric_(generic, compilation);
    }

    return false;
  }

  private static bool CanCovariantlyCastGeneric_(
      INamedTypeSymbol genericType,
      Compilation? compilation = null) {
    // Only interfaces (or [GenerateReadOnly] types whose IReadOnly* counterpart is
    // an interface) support CLR generic covariance.
    var isTargetInterface =
        genericType.IsInterface() ||
        genericType.HasAttribute<GenerateReadOnlyAttribute>();
    if (!isTargetInterface) {
      return false;
    }

    TypeParameterSymbolVarianceSet? readOnlyVariance = null;
    if (genericType.HasAttribute<GenerateReadOnlyAttribute>()) {
      var orig = genericType.OriginalDefinition;
      var constMembers = orig.ParseMembers().WhereApplicableForConst(orig).ToArray();
      var parentTypes = types.RoContainerBuilder
          .GetDirectBaseTypeAndInterfaces(orig)
          .Where(i => i.HasAttribute<GenerateReadOnlyAttribute>() ||
                      types.RoContainerBuilder.IsTypeAlreadyConst(i))
          .ToArray();
      readOnlyVariance = new TypeParameterSymbolVarianceSet(
          orig,
          orig.TypeParameters,
          parentTypes,
          constMembers);
    }

    for (var i = 0; i < genericType.TypeArguments.Length; ++i) {
      var typeArg = genericType.TypeArguments[i];
      var typeParam = genericType.OriginalDefinition.TypeParameters[i];
      if (!TypeChangesUnderReadOnly_(typeArg, typeParam, compilation)) {
        continue;
      }

      var variance = typeParam.Variance;
      if (variance == VarianceKind.None && readOnlyVariance != null) {
        variance = readOnlyVariance.AllowedVariance(typeParam);
      }

      if (variance != VarianceKind.Out ||
          !typeArg.IsReferenceType ||
          !CanCovariantlyCastOrImplicit_(typeArg, compilation)) {
        return false;
      }
    }

    return true;
  }
}
