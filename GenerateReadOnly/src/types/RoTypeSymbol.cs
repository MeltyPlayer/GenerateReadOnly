using Microsoft.CodeAnalysis;

namespace readOnly.types;

internal interface IRoTypeSymbol {
  bool MakeConst { get; }
  ITypeSymbol TypeSymbol { get; }
}

internal sealed class RoTypeSymbol(
    ITypeSymbol typeSymbol,
    bool makeConst,
    ISymbol? symbolForAttributeChecks = null) : IRoTypeSymbol {
  public ITypeSymbol TypeSymbol { get; } = typeSymbol;
  public bool MakeConst { get; } = makeConst;
  public ISymbol? SymbolForAttributeChecks { get; } = symbolForAttributeChecks;
}