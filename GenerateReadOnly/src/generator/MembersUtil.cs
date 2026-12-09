using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;

using readOnly.util.symbols;
using readOnly.util.types;

namespace readOnly.generator;

internal static class MembersUtil {
  public static IEnumerable<ISymbol> ParseMembers(
      this INamedTypeSymbol typeSymbol)
    => FilterMembers_(
        TypeInfoParser.ParseMembers(typeSymbol),
        typeSymbol);

  public static IEnumerable<ISymbol> ParseMembersDeclaredOnly(
      this INamedTypeSymbol typeSymbol)
    => FilterMembers_(
        typeSymbol
            .GetMembers()
            .Where(m => !m.IsStatic && !m.Name.Contains("k__BackingField"))
            .Select(m => (TypeInfoParser.ParseMember(m), m)),
        typeSymbol);

  private static IEnumerable<ISymbol> FilterMembers_(
      IEnumerable<(TypeInfoParser.ParseStatus parseStatus, ISymbol memberSymbol)>
          parsedMembers,
      INamedTypeSymbol ownerType) {
    var allowInternal = !ownerType.IsExternallyVisible();
    return parsedMembers
           .Where(parsedMember => {
                    var (parseStatus, memberSymbol) = parsedMember;
                    if (parseStatus ==
                        TypeInfoParser.ParseStatus
                                      .NOT_A_FIELD_OR_PROPERTY_OR_METHOD) {
                      return false;
                    }

                    if (!IsAccessible_(
                            memberSymbol.DeclaredAccessibility,
                            allowInternal)) {
                      return false;
                    }

                    if (memberSymbol is IPropertySymbol) {
                      return true;
                    }

                    if (memberSymbol is IMethodSymbol {
                            AssociatedSymbol: null
                        }) {
                      return true;
                    }

                    return false;
                  })
           .Select(parsedMember => parsedMember.Item2);
  }

  public static IEnumerable<ISymbol> WhereApplicableForConst(
      this IEnumerable<ISymbol> enumerable,
      INamedTypeSymbol? ownerType = null)
    => enumerable.Where(e => e.IsApplicableForConst(ownerType));

  public static bool IsApplicableForConst(
      this ISymbol e,
      INamedTypeSymbol? ownerType = null) {
    if (e is IPropertySymbol { GetMethod: { } getMethod }) {
      var allowInternal = ownerType != null && !ownerType.IsExternallyVisible();
      return IsAccessible_(getMethod.DeclaredAccessibility, allowInternal);
    }

    if (e is IMethodSymbol methodSymbol &&
        methodSymbol.HasAttribute<ConstAttribute>()) {
      return true;
    }

    return false;
  }

  private static bool IsAccessible_(
      Accessibility accessibility,
      bool allowInternal)
    => accessibility == Accessibility.Public ||
       (allowInternal && accessibility == Accessibility.Internal);
}