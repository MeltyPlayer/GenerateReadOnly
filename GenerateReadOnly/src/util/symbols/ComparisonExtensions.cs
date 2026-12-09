using System;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;

using readOnly.util.enumerables;


namespace readOnly.util.symbols;

public static class ComparisonExtensions {
  public static bool IsType<T>(this ISymbol symbol)
    => symbol.IsInSameNamespaceAs<T>() &&
       symbol.Name == typeof(T).Name &&
       symbol.GetArity() == typeof(T).GenericTypeArguments.Length;

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public static bool IsType(this ISymbol symbol, Type expectedType) {
    var expectedName = expectedType.Name;

    int expectedArity = 0;
    var indexOfBacktick = expectedName.IndexOf('`');
    if (indexOfBacktick != -1) {
      expectedArity = int.Parse(
          expectedName.Substring(indexOfBacktick + 1),
          CultureInfo.InvariantCulture);
      expectedName = expectedName.Substring(0, indexOfBacktick);
    }

    return symbol.Name == expectedName &&
           symbol.IsInSameNamespaceAs(expectedType) &&
           symbol.GetArity() == expectedArity;
  }

  public static bool Implements(this ISymbol symbol,
                                Type type,
                                out INamedTypeSymbol matchingType) {
    var match = symbol.Yield()
                      .Concat((symbol as ITypeSymbol)?.AllInterfaces ??
                              Enumerable.Empty<ITypeSymbol>())
                      .Concat(symbol.GetBaseTypes())
                      .SingleOrDefault(s => s.IsType(type)) as
        INamedTypeSymbol;
    matchingType = match!;
    return match != null;
  }
}