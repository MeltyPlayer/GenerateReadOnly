using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;


namespace readOnly.util.symbols;

public interface ITypeParameterSymbolVarianceSet {
  VarianceKind AllowedVariance(ITypeParameterSymbol typeParameterSymbol);
}

[Flags]
public enum AllowedVarianceType {
  NONE = 0,
  OUT = 1,
  IN = 2,

  BOTH = OUT | IN
}

public static class AllowedVarianceTypeExtensions {
  public static bool AllowsOut(this AllowedVarianceType allowedVariance)
    => (allowedVariance & AllowedVarianceType.OUT) != 0;

  public static bool AllowsIn(this AllowedVarianceType allowedVariance)
    => (allowedVariance & AllowedVarianceType.IN) != 0;

  public static VarianceKind ToVarianceKind(
      this AllowedVarianceType allowedVariance)
    => allowedVariance.AllowsOut() ? VarianceKind.Out :
        allowedVariance.AllowsIn() ? VarianceKind.In : VarianceKind.None;

  public static AllowedVarianceType Intersection(
      this AllowedVarianceType allowedVariance,
      AllowedVarianceType other)
    => allowedVariance & other;

  public static AllowedVarianceType Intersection(
      this AllowedVarianceType allowedVariance,
      VarianceKind varianceKind)
    => allowedVariance & varianceKind.ToAllowedVariance();

  public static AllowedVarianceType ToAllowedVariance(
      this VarianceKind varianceKind)
    => varianceKind switch {
        VarianceKind.Out  => AllowedVarianceType.OUT,
        VarianceKind.In   => AllowedVarianceType.IN,
        VarianceKind.None => AllowedVarianceType.NONE,
        _                 => AllowedVarianceType.NONE,
    };

  public static AllowedVarianceType Compose(
      this AllowedVarianceType outer,
      VarianceKind inner) {
    if (outer == AllowedVarianceType.NONE || inner == VarianceKind.None) {
      return AllowedVarianceType.NONE;
    }

    if (outer == AllowedVarianceType.OUT) {
      return inner == VarianceKind.Out
          ? AllowedVarianceType.OUT
          : AllowedVarianceType.IN;
    }

    if (outer == AllowedVarianceType.IN) {
      return inner == VarianceKind.Out
          ? AllowedVarianceType.IN
          : AllowedVarianceType.OUT;
    }

    return AllowedVarianceType.NONE;
  }
}

public class TypeParameterSymbolVarianceSet
    : ITypeParameterSymbolVarianceSet {
  private readonly Dictionary<ITypeSymbol, AllowedVarianceType> impl_
      = new(SymbolEqualityComparer.Default);
  private readonly INamedTypeSymbol? containerSymbol_;

  public TypeParameterSymbolVarianceSet(
      IEnumerable<ITypeParameterSymbol> containerTypeParameterSymbols,
      IEnumerable<INamedTypeSymbol> parentTypes,
      IReadOnlyList<ISymbol> constMembers)
      : this(null, containerTypeParameterSymbols, parentTypes, constMembers) { }

  public TypeParameterSymbolVarianceSet(
      INamedTypeSymbol? containerSymbol,
      IEnumerable<ITypeParameterSymbol> containerTypeParameterSymbols,
      IEnumerable<INamedTypeSymbol> parentTypes,
      IReadOnlyList<ISymbol> constMembers) {
    this.containerSymbol_ = containerSymbol;

    var knownContainerTypeParameterSymbols
        = new HashSet<ITypeSymbol>(containerTypeParameterSymbols,
                                   SymbolEqualityComparer.Default);

    foreach (var containerTypeParameter in
             knownContainerTypeParameterSymbols) {
      this.impl_[containerTypeParameter] = AllowedVarianceType.BOTH;
    }

    var visited
        = new HashSet<(ITypeSymbol Symbol, AllowedVarianceType Polarity)>(
            new VisitedKeyComparer());

    // Visit container type parameter constraints.
    foreach (var containerTypeParameter in
             knownContainerTypeParameterSymbols.OfType<ITypeParameterSymbol>()) {
      this.VisitContainerTypeParameterConstraints_(
          containerTypeParameter,
          visited,
          knownContainerTypeParameterSymbols);
    }

    foreach (var parentType in parentTypes) {
      this.Visit_(parentType,
                 AllowedVarianceType.OUT,
                 visited,
                 knownContainerTypeParameterSymbols);
    }

    foreach (var constMember in constMembers) {
      ITypeSymbol returnType;
      ImmutableArray<IParameterSymbol> parameters;
      ImmutableArray<ITypeParameterSymbol> methodTypeParameters
          = ImmutableArray<ITypeParameterSymbol>.Empty;
      switch (constMember) {
        case IPropertySymbol propertySymbol: {
          returnType = propertySymbol.Type;
          parameters = propertySymbol.Parameters;
          break;
        }
        case IMethodSymbol methodSymbol: {
          returnType = methodSymbol.ReturnType;
          parameters = methodSymbol.Parameters;
          methodTypeParameters = methodSymbol.TypeParameters;
          break;
        }
        default:
          throw new NotImplementedException();
      }

      this.VisitReturnType_(returnType,
                            constMember,
                            visited,
                            knownContainerTypeParameterSymbols);

      foreach (var parameter in parameters) {
        var parameterPolarity = parameter.RefKind is RefKind.None or RefKind.In
            ? AllowedVarianceType.IN
            : AllowedVarianceType.NONE;
        this.Visit_(parameter.Type,
                   parameterPolarity,
                   visited,
                   knownContainerTypeParameterSymbols);
      }

      foreach (var methodTypeParameter in methodTypeParameters) {
        foreach (var constraintType in methodTypeParameter.ConstraintTypes) {
          this.Visit_(constraintType,
                     AllowedVarianceType.NONE,
                     visited,
                     knownContainerTypeParameterSymbols);
        }
      }
    }
  }

  public VarianceKind AllowedVariance(
      ITypeParameterSymbol typeParameterSymbol)
    => this.impl_[typeParameterSymbol].ToVarianceKind();

  private void VisitContainerTypeParameterConstraints_(
      ITypeParameterSymbol containerTypeParameter,
      ISet<(ITypeSymbol, AllowedVarianceType)> visited,
      ISet<ITypeSymbol> knownContainerTypeParameterSymbols) {
    foreach (var constraintType in containerTypeParameter.ConstraintTypes) {
      if (this.IsSelfReferentialReadOnlyCrtpConstraint_(
              containerTypeParameter,
              constraintType)) {
        continue;
      }

      this.Visit_(constraintType,
                 AllowedVarianceType.NONE,
                 visited,
                 knownContainerTypeParameterSymbols);
    }
  }

  private bool IsSelfReferentialReadOnlyCrtpConstraint_(
      ITypeParameterSymbol ownerTypeParameter,
      ITypeSymbol constraintType) {
    if (this.containerSymbol_ == null ||
        ownerTypeParameter.HasAttribute<KeepMutableTypeAttribute>() ||
        constraintType is not INamedTypeSymbol { IsGenericType: true } named ||
        !SymbolEqualityComparer.Default.Equals(
            named.OriginalDefinition,
            this.containerSymbol_.OriginalDefinition)) {
      return false;
    }

    var typeArgs = named.TypeArguments;
    var typeParams = this.containerSymbol_.TypeParameters;
    for (var i = 0; i < typeParams.Length; ++i) {
      if (SymbolEqualityComparer.Default.Equals(
              typeParams[i],
              ownerTypeParameter)) {
        if (!SymbolEqualityComparer.Default.Equals(
                typeArgs[i],
                ownerTypeParameter)) {
          return false;
        }
      } else if (knownReferencesTypeParam_(typeArgs[i], ownerTypeParameter)) {
        return false;
      }
    }

    return true;

    static bool knownReferencesTypeParam_(
        ITypeSymbol candidate,
        ITypeParameterSymbol target) {
      if (SymbolEqualityComparer.Default.Equals(candidate, target)) {
        return true;
      }

      if (candidate is INamedTypeSymbol { IsGenericType: true } g) {
        foreach (var arg in g.TypeArguments) {
          if (knownReferencesTypeParam_(arg, target)) {
            return true;
          }
        }
      }

      if (candidate is IArrayTypeSymbol arr) {
        return knownReferencesTypeParam_(arr.ElementType, target);
      }

      return false;
    }
  }

  private void VisitReturnType_(
      ITypeSymbol returnType,
      ISymbol memberSymbol,
      ISet<(ITypeSymbol, AllowedVarianceType)> visited,
      ISet<ITypeSymbol> knownContainerTypeParameterSymbols) {
    // Built-in mutable collections like List<T>, IList<T>, and ICollection<T>
    // convert to covariant IReadOnlyList<out T> / IReadOnlyCollection<out T>
    // unless [KeepMutableType] keeps the mutable type.
    if (!memberSymbol.HasAttribute<KeepMutableTypeAttribute>() &&
        returnType is INamedTypeSymbol { IsGenericType: true } named &&
        (named.IsType(typeof(List<>)) ||
         named.IsType(typeof(IList<>)) ||
         named.IsType(typeof(ICollection<>)))) {
      foreach (var typeArg in named.TypeArguments) {
        this.Visit_(typeArg,
                   AllowedVarianceType.OUT,
                   visited,
                   knownContainerTypeParameterSymbols);
      }
      return;
    }

    this.Visit_(returnType,
               AllowedVarianceType.OUT,
               visited,
               knownContainerTypeParameterSymbols);
  }

  private void Visit_(
      ITypeSymbol currentTypeSymbol,
      AllowedVarianceType currentPolarity,
      ISet<(ITypeSymbol, AllowedVarianceType)> visited,
      ISet<ITypeSymbol> symbolsToMatchAgainst) {
    if (!visited.Add((currentTypeSymbol, currentPolarity))) {
      return;
    }

    if (symbolsToMatchAgainst.Contains(currentTypeSymbol)) {
      this.impl_[currentTypeSymbol] =
          this.impl_[currentTypeSymbol].Intersection(currentPolarity);
    }

    if (currentTypeSymbol is IArrayTypeSymbol arrayTypeSymbol) {
      this.Visit_(arrayTypeSymbol.ElementType,
                 AllowedVarianceType.NONE,
                 visited,
                 symbolsToMatchAgainst);
      return;
    }

    if (currentTypeSymbol.IsGenericTypeParameter(
            out var asTypeParameterSymbol)) {
      if (!symbolsToMatchAgainst.Contains(asTypeParameterSymbol)) {
        foreach (var constraintType in asTypeParameterSymbol.ConstraintTypes) {
          this.Visit_(constraintType,
                     AllowedVarianceType.NONE,
                     visited,
                     symbolsToMatchAgainst);
        }
      }
      return;
    }

    if (currentTypeSymbol.IsGenericZipped(out var typeParamsAndArgs)) {
      foreach (var (typeParam, typeArg) in typeParamsAndArgs) {
        foreach (var constraintType in typeParam.ConstraintTypes) {
          if (this.IsSelfReferentialReadOnlyCrtpConstraint_(
                  typeParam,
                  constraintType)) {
            continue;
          }

          this.Visit_(constraintType,
                     AllowedVarianceType.NONE,
                     visited,
                     symbolsToMatchAgainst);
        }

        var nextPolarity = currentPolarity.Compose(typeParam.Variance);
        this.Visit_(typeArg,
                   nextPolarity,
                   visited,
                   symbolsToMatchAgainst);
      }
    }
  }

  private sealed class VisitedKeyComparer
      : IEqualityComparer<(ITypeSymbol Symbol, AllowedVarianceType Polarity)> {
    public bool Equals(
        (ITypeSymbol Symbol, AllowedVarianceType Polarity) x,
        (ITypeSymbol Symbol, AllowedVarianceType Polarity) y)
      => x.Polarity == y.Polarity &&
         SymbolEqualityComparer.Default.Equals(x.Symbol, y.Symbol);

    public int GetHashCode(
        (ITypeSymbol Symbol, AllowedVarianceType Polarity) obj) {
      unchecked {
        return (SymbolEqualityComparer.Default.GetHashCode(obj.Symbol) * 397) ^
               (int) obj.Polarity;
      }
    }
  }
}
