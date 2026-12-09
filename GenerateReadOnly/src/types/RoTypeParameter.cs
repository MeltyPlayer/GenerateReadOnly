using Microsoft.CodeAnalysis;

namespace readOnly.types;

internal interface IRoTypeParameter {
  bool MakeConst { get; }
  ITypeParameterSymbol TypeParameterSymbol { get; }
}

internal sealed class RoTypeParameter(
    ITypeParameterSymbol typeParameterSymbol,
    bool makeConst) : IRoTypeParameter {
  public ITypeParameterSymbol TypeParameterSymbol { get; } = typeParameterSymbol;
  public bool MakeConst { get; } = makeConst;
}