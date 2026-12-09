using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using readOnly.util.asserts;
using readOnly.util.types;


namespace readOnly.util.symbols;

public static class SymbolTypeUtil {
  public static INamedTypeSymbol[] GetDeclaringTypesDownward(
      this ISymbol type) {
    var declaringTypes = new List<INamedTypeSymbol>();

    var declaringType = type.ContainingType;
    while (declaringType != null) {
      declaringTypes.Add(declaringType);
      declaringType = declaringType.ContainingType;
    }

    declaringTypes.Reverse();

    return declaringTypes.ToArray();
  }

  public static string GetGenericParameters(
      this IReadOnlyList<ITypeParameterSymbol> typeParameters)
    => new StringBuilder()
       .AppendGenericParameters(typeParameters)
       .ToString();

  public static StringBuilder AppendGenericParameters(
      this StringBuilder sb,
      IReadOnlyList<ITypeParameterSymbol> typeParameters) {
    if (typeParameters.Count <= 0) {
      return sb;
    }

    sb.Append('<');
    for (var i = 0; i < typeParameters.Count; ++i) {
      if (i > 0) {
        sb.Append(", ");
      }

      var typeParameter = typeParameters[i];
      sb.Append(typeParameter.Name.EscapeKeyword());
    }

    sb.Append('>');

    return sb;
  }

  public static StringBuilder AppendGenericArgumentsFor(
      this StringBuilder sb,
      ITypeSymbol sourceSymbol,
      ITypeSymbol referencedSymbol,
      Func<ITypeSymbol, ISymbol?, string>? convertName = null,
      Func<ITypeSymbol, IEnumerable<string>?>? getNamespaceParts = null) {
    if (referencedSymbol.IsGeneric(out var typeParameters,
                                   out var typeArguments) &&
        typeArguments.Length > 0) {
      sb.Append('<');
      for (var i = 0; i < typeArguments.Length; ++i) {
        if (i > 0) {
          sb.Append(", ");
        }

        var typeArgument = typeArguments[i];
        sb.Append(sourceSymbol.GetQualifiedNameFromCurrentSymbol(
                      typeArgument,
                      typeParameters[i],
                      convertName,
                      getNamespaceParts));
      }

      sb.Append('>');
    }

    return sb;
  }

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public static StringBuilder AppendSymbolQualifiers(
      this StringBuilder sb,
      INamedTypeSymbol typeSymbol)
    => sb.Append(typeSymbol.IsStatic ? "static " : "")
         .Append(SymbolTypeUtil.AccessibilityToModifier(
                     typeSymbol.DeclaredAccessibility))
         .Append(' ')
         .Append(typeSymbol is { IsAbstract: true, TypeKind: TypeKind.Class }
                     ? "abstract "
                     : "")
         .Append("partial ")
         .Append(typeSymbol.TypeKind switch {
             TypeKind.Class => typeSymbol.IsRecord ? "record" : "class",
             TypeKind.Struct => typeSymbol.IsRecord
                 ? "record struct"
                 : "struct",
             TypeKind.Interface => "interface",
             _                  => throw new ArgumentOutOfRangeException(
                                       nameof(typeSymbol)),
         });

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public static string AccessibilityToModifier(Accessibility accessibility)
    => accessibility switch {
        Accessibility.Private              => "private",
        Accessibility.Protected            => "protected",
        Accessibility.Internal             => "internal",
        Accessibility.ProtectedOrInternal  => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        Accessibility.Public               => "public",
        _ => throw new ArgumentOutOfRangeException(
            nameof(accessibility),
            accessibility,
            null)
    };

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public static string InterfaceMemberAccessibilityModifier(
      Accessibility interfaceAccessibility)
    => interfaceAccessibility == Accessibility.Internal
        ? "internal"
        : "public";

  public static bool IsExternallyVisible(this INamedTypeSymbol symbol) {
    var current = symbol;
    while (current != null) {
      if (current.DeclaredAccessibility is not (
          Accessibility.Public
          or Accessibility.Protected
          or Accessibility.ProtectedOrInternal)) {
        return false;
      }

      current = current.ContainingType;
    }

    return true;
  }

  public static string GetRefKindString(this RefKind refKind)
    => refKind switch {
        RefKind.In                   => "in",
        RefKind.Out                  => "out",
        RefKind.Ref                  => "ref",
        RefKind.RefReadOnlyParameter => "ref readonly",
        _                            => "",
    };

  public static string GetQualifiedNameFromCurrentSymbol(
      this ITypeSymbol sourceSymbol,
      ITypeSymbol referencedSymbol)
    => sourceSymbol.GetQualifiedNameFromCurrentSymbol(referencedSymbol, null);

  public static string GetQualifiedNameFromCurrentSymbol(
      this ITypeSymbol sourceSymbol,
      ITypeSymbol referencedSymbol,
      ISymbol? symbolForChecks,
      Func<ITypeSymbol, ISymbol?, string>? convertName = null,
      Func<ITypeSymbol, IEnumerable<string>?>? getNamespaceParts = null,
      bool convertTypeArguments = true) {
    if (referencedSymbol.IsArray(out var elementType)) {
      var arraySymbol = (IArrayTypeSymbol) referencedSymbol;
      var commas = arraySymbol.Rank > 1
          ? new string(',', arraySymbol.Rank - 1)
          : "";
      return
          $"{sourceSymbol.GetQualifiedNameFromCurrentSymbol(elementType, null, convertName, getNamespaceParts)}[{commas}]";
    }

    if (referencedSymbol.IsNullable(out var nullableType)) {
      if (referencedSymbol.IsType(typeof(Nullable<>))) {
        var referencedNamedTypeSymbol
            = Asserts.AsA<INamedTypeSymbol>(referencedSymbol);
        var typeArgument = referencedNamedTypeSymbol.TypeArguments.Single();
        var typeParameter = referencedNamedTypeSymbol.TypeParameters.Single();

        return
            $"{sourceSymbol.GetQualifiedNameFromCurrentSymbol(typeArgument, typeParameter, convertName, getNamespaceParts)}?";
      } else {
        return
            $"{sourceSymbol.GetQualifiedNameFromCurrentSymbol(nullableType, null, convertName, getNamespaceParts)}?";
      }
    }

    if (referencedSymbol.IsPrimitive(out var primitiveType) &&
        !referencedSymbol.IsEnum()) {
      // TODO: Is there a built-in for this?
      return primitiveType switch {
          PrimitiveType.BOOLEAN => "bool",
          PrimitiveType.SBYTE   => "sbyte",
          PrimitiveType.BYTE    => "byte",
          PrimitiveType.INT16   => "short",
          PrimitiveType.UINT16  => "ushort",
          PrimitiveType.INT32   => "int",
          PrimitiveType.UINT32  => "uint",
          PrimitiveType.INT64   => "long",
          PrimitiveType.UINT64  => "ulong",
          PrimitiveType.SINGLE  => "float",
          PrimitiveType.DOUBLE  => "double",
          PrimitiveType.CHAR    => "char",
          _                     => throw new ArgumentOutOfRangeException(
                                       nameof(referencedSymbol)),
      };
    }

    if (referencedSymbol.IsString()) {
      return "string";
    }

    if (referencedSymbol is ITypeSymbol { SpecialType: SpecialType.System_Decimal }) {
      return "decimal";
    }

    if (referencedSymbol is ITypeSymbol { SpecialType: SpecialType.System_Object }) {
      return "object";
    }

    if (referencedSymbol is ITypeSymbol { IsNativeIntegerType: true } nativeInt) {
      return nativeInt.SpecialType == SpecialType.System_IntPtr
          ? "nint"
          : "nuint";
    }

    if (referencedSymbol.TypeKind == TypeKind.Dynamic) {
      return "dynamic";
    }

    if (referencedSymbol.IsGenericTypeParameter(out _)) {
      return referencedSymbol.Name.EscapeKeyword();
    }

    if (referencedSymbol.IsType(typeof(void))) {
      return "void";
    }

    var sb = new StringBuilder();

    if (referencedSymbol.IsTuple(out var tupleElements)) {
      sb.Append('(');

      var genericArguments = tupleElements.ToArray();
      for (var i = 0; i < genericArguments.Length; ++i) {
        if (i > 0) {
          sb.Append(", ");
        }

        var tupleElement = genericArguments[i];
        var tupleItemName = tupleElement.Name;
        var tupleItemType = tupleElement.Type;
        sb.Append(sourceSymbol
                      .GetQualifiedNameFromCurrentSymbol(
                          tupleItemType,
                          null,
                          convertName,
                          getNamespaceParts));
        if (tupleItemName.Length > 0 && tupleItemName != $"Item{1 + i}") {
          sb.Append(' ');
          sb.Append(tupleItemName.EscapeKeyword());
        }
      }

      sb.Append(')');

      return sb.ToString();
    }

    var currentNamespace = sourceSymbol.GetContainingNamespaces()
                                       ?.Select(EscapeKeyword)
                                       .ToArray();
    var referencedNamespace =
        (getNamespaceParts != null
            ? getNamespaceParts(referencedSymbol)
            : referencedSymbol.GetContainingNamespaces())?
        .Select(EscapeKeyword)
        .ToArray();

    string mergedNamespaceText;
    if ((currentNamespace?.Length ?? 0) == 0 &&
        (referencedNamespace?.Length ?? 0) == 0) {
      mergedNamespaceText = "";
    } else if ((currentNamespace?.Length ?? 0) == 0) {
      mergedNamespaceText = $"{string.Join(".", referencedNamespace)}.";
    } else if (referencedNamespace == null) {
      mergedNamespaceText = $"{string.Join(".", currentNamespace)}.";
    } else if (referencedNamespace.Length == 0) {
      mergedNamespaceText = "global::";
    } else {
      bool allMatching = true;
      for (var i = 0;
           i < Math.Min(currentNamespace!.Length, referencedNamespace!.Length);
           ++i) {
        if (currentNamespace[i] != referencedNamespace[i]) {
          allMatching = false;
          break;
        }
      }

      var namespaces = new List<string>();
      var matching = allMatching;
      for (var i = 0; i < referencedNamespace.Length; ++i) {
        if (matching &&
            i >= currentNamespace.Length ||
            (i < referencedNamespace.Length &&
             i < currentNamespace.Length &&
             referencedNamespace[i] != currentNamespace[i])) {
          matching = false;
        }

        if (!matching) {
          namespaces.Add(referencedNamespace[i]);
        }
      }

      mergedNamespaceText = namespaces.Count > 0
          ? $"{(!allMatching && IsLeadingSegmentShadowed_(sourceSymbol, namespaces[0]) ? "global::" : "")}{string.Join(".", namespaces)}."
          : "";
    }

    sb.Append(mergedNamespaceText);

    foreach (var container in referencedSymbol.GetDeclaringTypesDownward()) {
      sb.Append(container.Name.EscapeKeyword());
      sb.AppendGenericArgumentsFor(
          sourceSymbol,
          container,
          null,
          getNamespaceParts);
      sb.Append('.');
    }

    sb.Append(convertName != null
                  ? convertName(referencedSymbol, symbolForChecks)
                  : referencedSymbol.Name.EscapeKeyword());

    sb.AppendGenericArgumentsFor(sourceSymbol,
                                 referencedSymbol,
                                 convertTypeArguments ? convertName : null,
                                 getNamespaceParts);

    return sb.ToString();
  }

  private static bool IsLeadingSegmentShadowed_(
      ITypeSymbol sourceSymbol,
      string firstSegment) {
    var unescaped = firstSegment.StartsWith("@", StringComparison.Ordinal)
        ? firstSegment.Substring(1)
        : firstSegment;

    var currentType = sourceSymbol as INamedTypeSymbol ?? sourceSymbol.ContainingType;
    while (currentType != null) {
      if (currentType.GetMembers(unescaped).Length > 0 ||
          string.Equals(currentType.Name, unescaped, StringComparison.Ordinal)) {
        return true;
      }

      currentType = currentType.ContainingType;
    }

    var currentNs = sourceSymbol.ContainingNamespace;
    while (currentNs != null && !currentNs.IsGlobalNamespace) {
      if (currentNs.GetMembers(unescaped).Any()) {
        return true;
      }

      currentNs = currentNs.ContainingNamespace;
    }

    return false;
  }

  public static string EscapeKeyword(this string text)
    => !text.IsKeyword() ? text : $"@{text}";

  public static bool IsKeyword(this string text)
    => SyntaxFacts.GetKeywordKind(text) != SyntaxKind.None;
}