using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using readOnly.util.symbols;
using readOnly.util.text;

namespace readOnly.generator;

internal enum RoAdapterKind {
  Enumerable,
  Collection,
  ReadOnlyCollection,
  List,
  ReadOnlyList,
  Set,
  ReadOnlySet,
  Dictionary,
  ReadOnlyDictionary,
  DictionaryWithKey,
  ReadOnlyDictionaryWithKey,
  Array,
}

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
  public static RoConversionResult BuildConversion(
      ITypeSymbol sourceContainerSymbol,
      ISymbol? symbolForAttributeChecks,
      ITypeSymbol typeSymbol,
      string expression,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      ISet<RoAdapterKind> requiredAdapters,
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
        requiredAdapters,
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
      ISet<RoAdapterKind> requiredAdapters,
      ref int depth) {
    if ((symbolForAttributeChecks ?? typeSymbol)
        .HasAttribute<KeepMutableTypeAttribute>()) {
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
          requiredAdapters,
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
          requiredAdapters,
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
            requiredAdapters,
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
          requiredAdapters,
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

      requiredAdapters.Add(RoAdapterKind.Array);
      return new RoConversionResult(
          $"__RoConvertArray<{srcElemName}, {tgtElemName}>({expression}, {paramName} => {lambdaBody})",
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
            requiredAdapters,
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
            RoAdapterKind.Set,
            semanticModel,
            syntax,
            requiredAdapters,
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
          isList ? RoAdapterKind.List : RoAdapterKind.Collection,
          semanticModel,
          syntax,
          requiredAdapters,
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
            requiredAdapters,
            ref depth);
      }

      if (genericType.GetCorrectGenericTypeName_() == "System.Collections.Generic.IReadOnlySet") {
        var setElem = genericType.TypeArguments[0];
        if (!TypeChangesUnderReadOnly_(setElem, null, semanticModel.Compilation)) {
          return new RoConversionResult(expression, false);
        }

        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            setElem,
            expression,
            RoAdapterKind.ReadOnlySet,
            semanticModel,
            syntax,
            requiredAdapters,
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

        var kind = genericType.IsType(typeof(IReadOnlyList<>))
            ? RoAdapterKind.ReadOnlyList
            : genericType.IsType(typeof(IReadOnlyCollection<>))
                ? RoAdapterKind.ReadOnlyCollection
                : RoAdapterKind.Enumerable;
        return BuildSequenceAdapterConversion_(
            sourceContainerSymbol,
            elemType,
            expression,
            kind,
            semanticModel,
            syntax,
            requiredAdapters,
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
      RoAdapterKind adapterKind,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      ISet<RoAdapterKind> requiredAdapters,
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
        requiredAdapters,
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

    requiredAdapters.Add(adapterKind);
    var factoryName = adapterKind switch {
        RoAdapterKind.Enumerable         => "__RoWrapEnumerable",
        RoAdapterKind.Collection         => "__RoWrapCollection",
        RoAdapterKind.ReadOnlyCollection => "__RoWrapReadOnlyCollection",
        RoAdapterKind.List               => "__RoWrapList",
        RoAdapterKind.ReadOnlyList       => "__RoWrapReadOnlyList",
        RoAdapterKind.Set                => "__RoWrapSet",
        RoAdapterKind.ReadOnlySet        => "__RoWrapReadOnlySet",
        _ => throw new ArgumentOutOfRangeException(nameof(adapterKind)),
    };

    return new RoConversionResult(
        $"{factoryName}<{srcElemName}, {tgtElemName}>({expression}, {paramName} => {lambdaBody})",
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
      ISet<RoAdapterKind> requiredAdapters,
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
        requiredAdapters,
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
      var kind = isReadOnlyInterface
          ? RoAdapterKind.ReadOnlyDictionary
          : RoAdapterKind.Dictionary;
      requiredAdapters.Add(kind);
      var factoryName = isReadOnlyInterface
          ? "__RoWrapReadOnlyDictionary"
          : "__RoWrapDictionary";
      return new RoConversionResult(
          $"{factoryName}<{srcKeyName}, {srcValName}, {tgtValName}>({expression}, {valParam} => {valLambdaBody})",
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
        requiredAdapters,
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

    var withKeyKind = isReadOnlyInterface
        ? RoAdapterKind.ReadOnlyDictionaryWithKey
        : RoAdapterKind.DictionaryWithKey;
    requiredAdapters.Add(withKeyKind);
    var withKeyFactory = isReadOnlyInterface
        ? "__RoWrapReadOnlyDictionaryWithKey"
        : "__RoWrapDictionaryWithKey";
    return new RoConversionResult(
        $"{withKeyFactory}<{srcKeyName}, {srcValName}, {tgtKeyName}, {tgtValName}>({expression}, {keyParam} => {keyLambdaBody}, {valParam} => {valLambdaBody})",
        false);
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
    if ((symbolForAttributeChecks ?? typeSymbol)
        .HasAttribute<KeepMutableTypeAttribute>()) {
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
    if ((symbolForChecks ?? typeSymbol).HasAttribute<KeepMutableTypeAttribute>()) {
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
    if ((symbolForChecks ?? typeSymbol).HasAttribute<KeepMutableTypeAttribute>()) {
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
          generic.IsType(typeof(IEnumerable<>))) {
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

  public static void WriteRequiredAdapters(
      ISourceWriter sw,
      ISet<RoAdapterKind> requiredAdapters) {
    if (requiredAdapters.Count == 0) {
      return;
    }

    var needsDictAdapter =
        requiredAdapters.Contains(RoAdapterKind.Dictionary);
    var needsRoDictAdapter =
        requiredAdapters.Contains(RoAdapterKind.ReadOnlyDictionary);
    var needsDictWithKeyAdapter =
        requiredAdapters.Contains(RoAdapterKind.DictionaryWithKey);
    var needsRoDictWithKeyAdapter =
        requiredAdapters.Contains(RoAdapterKind.ReadOnlyDictionaryWithKey);

    if (requiredAdapters.Contains(RoAdapterKind.Array)) {
      sw.WriteLine("""
                   private static TTarget[] __RoConvertArray<TSource, TTarget>(
                       TSource[] source,
                       global::System.Func<TSource, TTarget> convert)
                     => global::System.Array.ConvertAll(
                         source,
                         new global::System.Converter<TSource, TTarget>(convert));
                   """);
    }

    if (requiredAdapters.Contains(RoAdapterKind.Enumerable)) {
      sw.WriteLine("""
                   private static global::System.Collections.Generic.IEnumerable<TTarget>
                       __RoWrapEnumerable<TSource, TTarget>(
                           global::System.Collections.Generic.IEnumerable<TSource> source,
                           global::System.Func<TSource, TTarget> convert) {
                     foreach (var item in source) {
                       yield return convert(item);
                     }
                   }
                   """);
    }

    if (requiredAdapters.Contains(RoAdapterKind.Collection) ||
        requiredAdapters.Contains(RoAdapterKind.ReadOnlyCollection)) {
      sw.WriteLine("""
                   private sealed class __RoCollectionAdapter<TSource, TTarget>
                       : global::System.Collections.Generic.IReadOnlyCollection<TTarget> {
                     private readonly global::System.Collections.Generic.IEnumerable<TSource> source_;
                     private readonly global::System.Func<int> count_;
                     private readonly global::System.Func<TSource, TTarget> convert_;

                     public __RoCollectionAdapter(
                         global::System.Collections.Generic.IEnumerable<TSource> source,
                         global::System.Func<int> count,
                         global::System.Func<TSource, TTarget> convert) {
                       this.source_ = source;
                       this.count_ = count;
                       this.convert_ = convert;
                     }

                     public int Count => this.count_();

                     public global::System.Collections.Generic.IEnumerator<TTarget> GetEnumerator() {
                       foreach (var item in this.source_) {
                         yield return this.convert_(item);
                       }
                     }

                     global::System.Collections.IEnumerator
                         global::System.Collections.IEnumerable.GetEnumerator()
                       => this.GetEnumerator();
                   }
                   """);

      if (requiredAdapters.Contains(RoAdapterKind.Collection)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlyCollection<TTarget>
                         __RoWrapCollection<TSource, TTarget>(
                             global::System.Collections.Generic.ICollection<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoCollectionAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           convert);
                     """);
      }

      if (requiredAdapters.Contains(RoAdapterKind.ReadOnlyCollection)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlyCollection<TTarget>
                         __RoWrapReadOnlyCollection<TSource, TTarget>(
                             global::System.Collections.Generic.IReadOnlyCollection<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoCollectionAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           convert);
                     """);
      }
    }

    if (requiredAdapters.Contains(RoAdapterKind.List) ||
        requiredAdapters.Contains(RoAdapterKind.ReadOnlyList)) {
      sw.WriteLine("""
                   private sealed class __RoListAdapter<TSource, TTarget>
                       : global::System.Collections.Generic.IReadOnlyList<TTarget> {
                     private readonly global::System.Collections.Generic.IEnumerable<TSource> source_;
                     private readonly global::System.Func<int> count_;
                     private readonly global::System.Func<int, TSource> getAt_;
                     private readonly global::System.Func<TSource, TTarget> convert_;

                     public __RoListAdapter(
                         global::System.Collections.Generic.IEnumerable<TSource> source,
                         global::System.Func<int> count,
                         global::System.Func<int, TSource> getAt,
                         global::System.Func<TSource, TTarget> convert) {
                       this.source_ = source;
                       this.count_ = count;
                       this.getAt_ = getAt;
                       this.convert_ = convert;
                     }

                     public int Count => this.count_();
                     public TTarget this[int index] => this.convert_(this.getAt_(index));

                     public global::System.Collections.Generic.IEnumerator<TTarget> GetEnumerator() {
                       foreach (var item in this.source_) {
                         yield return this.convert_(item);
                       }
                     }

                     global::System.Collections.IEnumerator
                         global::System.Collections.IEnumerable.GetEnumerator()
                       => this.GetEnumerator();
                   }
                   """);

      if (requiredAdapters.Contains(RoAdapterKind.List)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlyList<TTarget>
                         __RoWrapList<TSource, TTarget>(
                             global::System.Collections.Generic.IList<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoListAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           i => source[i],
                           convert);
                     """);
      }

      if (requiredAdapters.Contains(RoAdapterKind.ReadOnlyList)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlyList<TTarget>
                         __RoWrapReadOnlyList<TSource, TTarget>(
                             global::System.Collections.Generic.IReadOnlyList<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoListAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           i => source[i],
                           convert);
                     """);
      }
    }

    if (requiredAdapters.Contains(RoAdapterKind.Set) ||
        requiredAdapters.Contains(RoAdapterKind.ReadOnlySet)) {
      sw.WriteLine("""
                   private sealed class __RoSetAdapter<TSource, TTarget>
                       : global::System.Collections.Generic.IReadOnlySet<TTarget> {
                     private readonly global::System.Collections.Generic.IEnumerable<TSource> source_;
                     private readonly global::System.Func<int> count_;
                     private readonly global::System.Func<TSource, bool> containsSource_;
                     private readonly global::System.Func<TSource, TTarget> convert_;

                     public __RoSetAdapter(
                         global::System.Collections.Generic.IEnumerable<TSource> source,
                         global::System.Func<int> count,
                         global::System.Func<TSource, bool> containsSource,
                         global::System.Func<TSource, TTarget> convert) {
                       this.source_ = source;
                       this.count_ = count;
                       this.containsSource_ = containsSource;
                       this.convert_ = convert;
                     }

                     public int Count => this.count_();

                     public bool Contains(TTarget item)
                       => item is TSource s && this.containsSource_(s);

                     public bool IsProperSubsetOf(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().IsProperSubsetOf(other);

                     public bool IsProperSupersetOf(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().IsProperSupersetOf(other);

                     public bool IsSubsetOf(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().IsSubsetOf(other);

                     public bool IsSupersetOf(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().IsSupersetOf(other);

                     public bool Overlaps(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().Overlaps(other);

                     public bool SetEquals(
                         global::System.Collections.Generic.IEnumerable<TTarget> other)
                       => this.ToTargetSet_().SetEquals(other);

                     private global::System.Collections.Generic.HashSet<TTarget> ToTargetSet_()
                       => new global::System.Collections.Generic.HashSet<TTarget>(this);

                     public global::System.Collections.Generic.IEnumerator<TTarget> GetEnumerator() {
                       foreach (var item in this.source_) {
                         yield return this.convert_(item);
                       }
                     }

                     global::System.Collections.IEnumerator
                         global::System.Collections.IEnumerable.GetEnumerator()
                       => this.GetEnumerator();
                   }
                   """);

      if (requiredAdapters.Contains(RoAdapterKind.Set)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlySet<TTarget>
                         __RoWrapSet<TSource, TTarget>(
                             global::System.Collections.Generic.ISet<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoSetAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           item => source.Contains(item),
                           convert);
                     """);
      }

      if (requiredAdapters.Contains(RoAdapterKind.ReadOnlySet)) {
        sw.WriteLine("""
                     private static global::System.Collections.Generic.IReadOnlySet<TTarget>
                         __RoWrapReadOnlySet<TSource, TTarget>(
                             global::System.Collections.Generic.IReadOnlySet<TSource> source,
                             global::System.Func<TSource, TTarget> convert)
                       => new __RoSetAdapter<TSource, TTarget>(
                           source,
                           () => source.Count,
                           item => source.Contains(item),
                           convert);
                     """);
      }
    }

    if (needsDictAdapter) {
      WriteDictionaryAdapter_(
          sw,
          "__RoDictionaryAdapter",
          "__RoWrapDictionary",
          "global::System.Collections.Generic.IDictionary");
    }

    if (needsRoDictAdapter) {
      WriteDictionaryAdapter_(
          sw,
          "__RoReadOnlyDictionaryAdapter",
          "__RoWrapReadOnlyDictionary",
          "global::System.Collections.Generic.IReadOnlyDictionary");
    }

    if (needsDictWithKeyAdapter) {
      WriteDictionaryWithKeyAdapter_(
          sw,
          "__RoDictionaryWithKeyAdapter",
          "__RoWrapDictionaryWithKey",
          "global::System.Collections.Generic.IDictionary");
    }

    if (needsRoDictWithKeyAdapter) {
      WriteDictionaryWithKeyAdapter_(
          sw,
          "__RoReadOnlyDictionaryWithKeyAdapter",
          "__RoWrapReadOnlyDictionaryWithKey",
          "global::System.Collections.Generic.IReadOnlyDictionary");
    }
  }

  private static void WriteDictionaryAdapter_(
      ISourceWriter sw,
      string className,
      string factoryName,
      string sourceInterfaceName) {
    sw.WriteLine($$"""
                 private sealed class {{className}}<TKey, TSourceVal, TTargetVal>
                     : global::System.Collections.Generic.IReadOnlyDictionary<TKey, TTargetVal> {
                   private readonly {{sourceInterfaceName}}<TKey, TSourceVal> source_;
                   private readonly global::System.Func<TSourceVal, TTargetVal> convertVal_;

                   public {{className}}(
                       {{sourceInterfaceName}}<TKey, TSourceVal> source,
                       global::System.Func<TSourceVal, TTargetVal> convertVal) {
                     this.source_ = source;
                     this.convertVal_ = convertVal;
                   }

                   public int Count => this.source_.Count;
                   public global::System.Collections.Generic.IEnumerable<TKey> Keys => this.source_.Keys;
                   public global::System.Collections.Generic.IEnumerable<TTargetVal> Values {
                     get {
                       foreach (var v in this.source_.Values) {
                         yield return this.convertVal_(v);
                       }
                     }
                   }
                   public TTargetVal this[TKey key] => this.convertVal_(this.source_[key]);
                   public bool ContainsKey(TKey key) => this.source_.ContainsKey(key);

                   public bool TryGetValue(TKey key, out TTargetVal value) {
                     if (this.source_.TryGetValue(key, out var raw)) {
                       value = this.convertVal_(raw);
                       return true;
                     }
                     value = default!;
                     return false;
                   }

                   public global::System.Collections.Generic.IEnumerator<
                       global::System.Collections.Generic.KeyValuePair<TKey, TTargetVal>> GetEnumerator() {
                     foreach (var kvp in this.source_) {
                       yield return new global::System.Collections.Generic.KeyValuePair<TKey, TTargetVal>(
                           kvp.Key,
                           this.convertVal_(kvp.Value));
                     }
                   }

                   global::System.Collections.IEnumerator
                       global::System.Collections.IEnumerable.GetEnumerator()
                     => this.GetEnumerator();
                 }

                 private static global::System.Collections.Generic.IReadOnlyDictionary<TKey, TTargetVal>
                     {{factoryName}}<TKey, TSourceVal, TTargetVal>(
                         {{sourceInterfaceName}}<TKey, TSourceVal> source,
                         global::System.Func<TSourceVal, TTargetVal> convertVal)
                   => new {{className}}<TKey, TSourceVal, TTargetVal>(source, convertVal);
                 """);
  }

  private static void WriteDictionaryWithKeyAdapter_(
      ISourceWriter sw,
      string className,
      string factoryName,
      string sourceInterfaceName) {
    sw.WriteLine($$"""
                 private sealed class {{className}}<TSourceKey, TSourceVal, TTargetKey, TTargetVal>
                     : global::System.Collections.Generic.IReadOnlyDictionary<TTargetKey, TTargetVal> {
                   private readonly {{sourceInterfaceName}}<TSourceKey, TSourceVal> source_;
                   private readonly global::System.Func<TSourceKey, TTargetKey> convertKey_;
                   private readonly global::System.Func<TSourceVal, TTargetVal> convertVal_;

                   public {{className}}(
                       {{sourceInterfaceName}}<TSourceKey, TSourceVal> source,
                       global::System.Func<TSourceKey, TTargetKey> convertKey,
                       global::System.Func<TSourceVal, TTargetVal> convertVal) {
                     this.source_ = source;
                     this.convertKey_ = convertKey;
                     this.convertVal_ = convertVal;
                   }

                   public int Count => this.source_.Count;
                   public global::System.Collections.Generic.IEnumerable<TTargetKey> Keys {
                     get {
                       foreach (var k in this.source_.Keys) {
                         yield return this.convertKey_(k);
                       }
                     }
                   }
                   public global::System.Collections.Generic.IEnumerable<TTargetVal> Values {
                     get {
                       foreach (var v in this.source_.Values) {
                         yield return this.convertVal_(v);
                       }
                     }
                   }
                   public TTargetVal this[TTargetKey key] =>
                       key is TSourceKey sourceKey
                           ? this.convertVal_(this.source_[sourceKey])
                           : throw new global::System.Collections.Generic.KeyNotFoundException();
                   public bool ContainsKey(TTargetKey key)
                     => key is TSourceKey sourceKey && this.source_.ContainsKey(sourceKey);

                   public bool TryGetValue(TTargetKey key, out TTargetVal value) {
                     if (key is TSourceKey sourceKey &&
                         this.source_.TryGetValue(sourceKey, out var raw)) {
                       value = this.convertVal_(raw);
                       return true;
                     }
                     value = default!;
                     return false;
                   }

                   public global::System.Collections.Generic.IEnumerator<
                       global::System.Collections.Generic.KeyValuePair<TTargetKey, TTargetVal>> GetEnumerator() {
                     foreach (var kvp in this.source_) {
                       yield return new global::System.Collections.Generic.KeyValuePair<TTargetKey, TTargetVal>(
                           this.convertKey_(kvp.Key),
                           this.convertVal_(kvp.Value));
                     }
                   }

                   global::System.Collections.IEnumerator
                       global::System.Collections.IEnumerable.GetEnumerator()
                     => this.GetEnumerator();
                 }

                 private static global::System.Collections.Generic.IReadOnlyDictionary<TTargetKey, TTargetVal>
                     {{factoryName}}<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
                         {{sourceInterfaceName}}<TSourceKey, TSourceVal> source,
                         global::System.Func<TSourceKey, TTargetKey> convertKey,
                         global::System.Func<TSourceVal, TTargetVal> convertVal)
                   => new {{className}}<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
                       source,
                       convertKey,
                       convertVal);
                 """);
  }
}
