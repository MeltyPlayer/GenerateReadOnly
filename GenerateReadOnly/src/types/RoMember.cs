using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;

namespace readOnly.types;

internal enum RoMemberKind {
  Property,
  Indexer,
  Method,
}

internal sealed class RoMemberSignature : IEquatable<RoMemberSignature> {
  public RoMemberKind Kind { get; }
  public string Name { get; }
  public int TypeParameterCount { get; }
  public ImmutableArray<(ITypeSymbol Type, RefKind RefKind)> Parameters { get; }

  private RoMemberSignature(
      RoMemberKind kind,
      string name,
      int typeParameterCount,
      ImmutableArray<(ITypeSymbol Type, RefKind RefKind)> parameters) {
    this.Kind = kind;
    this.Name = name;
    this.TypeParameterCount = typeParameterCount;
    this.Parameters = parameters;
  }

  public static RoMemberSignature FromSymbol(ISymbol memberSymbol) {
    return memberSymbol switch {
        IPropertySymbol { IsIndexer: true } indexer => new RoMemberSignature(
            RoMemberKind.Indexer,
            "this",
            0,
            indexer.Parameters
                   .Select(p => (p.Type, p.RefKind))
                   .ToImmutableArray()),
        IPropertySymbol property => new RoMemberSignature(
            RoMemberKind.Property,
            property.Name,
            0,
            ImmutableArray<(ITypeSymbol, RefKind)>.Empty),
        IMethodSymbol method => new RoMemberSignature(
            RoMemberKind.Method,
            method.Name,
            method.Arity,
            method.Parameters
                  .Select(p => (p.Type, p.RefKind))
                  .ToImmutableArray()),
        _ => throw new ArgumentOutOfRangeException(nameof(memberSymbol))
    };
  }

  public static RoMemberSignature CreateMethod(
      string name,
      int typeParameterCount,
      IReadOnlyList<RoParameterInfo> parameters)
    => new(RoMemberKind.Method,
           name,
           typeParameterCount,
           parameters.Select(p => (p.Type.TypeSymbol, p.RefKind))
                     .ToImmutableArray());

  public static RoMemberSignature CreateIndexer(
      IReadOnlyList<RoParameterInfo> parameters)
    => new(RoMemberKind.Indexer,
           "this",
           0,
           parameters.Select(p => (p.Type.TypeSymbol, p.RefKind))
                     .ToImmutableArray());

  public static RoMemberSignature FromRoMember(IRoMember member) {
    return member switch {
        IRoIndexer indexer => new RoMemberSignature(
            RoMemberKind.Indexer,
            "this",
            0,
            indexer.Parameters
                   .Select(p => (p.Type.TypeSymbol, p.RefKind))
                   .ToImmutableArray()),
        IRoProperty property => new RoMemberSignature(
            RoMemberKind.Property,
            property.Name,
            0,
            ImmutableArray<(ITypeSymbol, RefKind)>.Empty),
        IRoMethod method => new RoMemberSignature(
            RoMemberKind.Method,
            method.Name,
            method.TypeParameters.Count,
            method.Parameters
                  .Select(p => (p.Type.TypeSymbol, p.RefKind))
                  .ToImmutableArray()),
        _ => throw new ArgumentOutOfRangeException(nameof(member))
    };
  }

  public bool Equals(RoMemberSignature? other) {
    if (other is null) {
      return false;
    }

    if (ReferenceEquals(this, other)) {
      return true;
    }

    if (this.Kind != other.Kind ||
        this.TypeParameterCount != other.TypeParameterCount ||
        this.Parameters.Length != other.Parameters.Length ||
        !string.Equals(this.Name, other.Name, StringComparison.Ordinal)) {
      return false;
    }

    for (var i = 0; i < this.Parameters.Length; ++i) {
      var (lhsType, lhsRef) = this.Parameters[i];
      var (rhsType, rhsRef) = other.Parameters[i];
      if (lhsRef != rhsRef ||
          !SymbolEqualityComparer.Default.Equals(lhsType, rhsType)) {
        return false;
      }
    }

    return true;
  }

  public override bool Equals(object? obj)
    => this.Equals(obj as RoMemberSignature);

  public override int GetHashCode() {
    unchecked {
      var hash = (int) this.Kind;
      hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.Name);
      hash = (hash * 397) ^ this.TypeParameterCount;
      hash = (hash * 397) ^ this.Parameters.Length;
      foreach (var (type, refKind) in this.Parameters) {
        hash = (hash * 397) ^ SymbolEqualityComparer.Default.GetHashCode(type);
        hash = (hash * 397) ^ (int) refKind;
      }
      return hash;
    }
  }
}

internal sealed class RoParameterInfo(
    IParameterSymbol? symbol,
    string name,
    RoTypeSymbol type,
    RefKind refKind,
    bool isParams,
    bool hasExplicitDefaultValue,
    object? explicitDefaultValue) {
  public IParameterSymbol? Symbol { get; } = symbol;
  public string Name { get; } = name;
  public RoTypeSymbol Type { get; } = type;
  public RefKind RefKind { get; } = refKind;
  public bool IsParams { get; } = isParams;
  public bool HasExplicitDefaultValue { get; } = hasExplicitDefaultValue;
  public object? ExplicitDefaultValue { get; } = explicitDefaultValue;

  public static RoParameterInfo FromSymbol(
      IParameterSymbol parameter,
      bool makeConst)
    => new(parameter,
           parameter.Name,
           new RoTypeSymbol(parameter.Type, makeConst, parameter),
           parameter.RefKind,
           parameter.IsParams,
           parameter.HasExplicitDefaultValue,
           parameter.HasExplicitDefaultValue
               ? parameter.ExplicitDefaultValue
               : null);
}

internal interface IRoMember {
  string Name { get; }
  ISymbol UnderlyingSymbol { get; }
  RoMemberSignature Signature { get; }
  bool IsConstMember { get; }
  bool IsReadOnlyInterfaceMember { get; }
  bool RequiresNewModifier { get; }
  INamedTypeSymbol DeclaringContainer { get; }
}

internal interface IRoMethod : IRoMember {
  IRoTypeSymbol ReturnType { get; }
  RefKind ReturnRefKind { get; }
  IReadOnlyList<RoParameterInfo> Parameters { get; }
  IReadOnlyList<ITypeParameterSymbol> TypeParameters { get; }
}

internal interface IRoProperty : IRoMember {
  IRoTypeSymbol Type { get; }
  RefKind ReturnRefKind { get; }
  bool HasGetter { get; }
  bool HasSetter { get; }
}

internal interface IRoIndexer : IRoProperty {
  IReadOnlyList<RoParameterInfo> Parameters { get; }
}

internal sealed class RoMethod(
    IMethodSymbol underlyingSymbol,
    INamedTypeSymbol declaringContainer,
    RoTypeSymbol returnType,
    IReadOnlyList<RoParameterInfo> parameters,
    IReadOnlyList<ITypeParameterSymbol> typeParameters,
    bool isConstMember,
    bool isReadOnlyInterfaceMember,
    bool requiresNewModifier,
    RefKind returnRefKind = RefKind.None) : IRoMethod {
  public string Name => underlyingSymbol.Name;
  public ISymbol UnderlyingSymbol => underlyingSymbol;
  public INamedTypeSymbol DeclaringContainer { get; } = declaringContainer;
  public IRoTypeSymbol ReturnType => this.ReturnTypeInfo;
  public RoTypeSymbol ReturnTypeInfo { get; } = returnType;
  public RefKind ReturnRefKind { get; } = returnRefKind;
  public IReadOnlyList<RoParameterInfo> Parameters { get; } = parameters;
  public IReadOnlyList<ITypeParameterSymbol> TypeParameters { get; }
    = typeParameters;
  public bool IsConstMember { get; } = isConstMember;
  public bool IsReadOnlyInterfaceMember { get; } = isReadOnlyInterfaceMember;
  public bool RequiresNewModifier { get; } = requiresNewModifier;
  public RoMemberSignature Signature { get; }
    = RoMemberSignature.CreateMethod(
        underlyingSymbol.Name,
        typeParameters.Count,
        parameters);
}

internal sealed class RoProperty(
    IPropertySymbol underlyingSymbol,
    INamedTypeSymbol declaringContainer,
    RoTypeSymbol type,
    bool hasGetter,
    bool hasSetter,
    bool isConstMember,
    bool isReadOnlyInterfaceMember,
    bool requiresNewModifier,
    RefKind returnRefKind = RefKind.None) : IRoProperty {
  public string Name => underlyingSymbol.Name;
  public ISymbol UnderlyingSymbol => underlyingSymbol;
  public INamedTypeSymbol DeclaringContainer { get; } = declaringContainer;
  public IRoTypeSymbol Type => this.TypeInfo;
  public RoTypeSymbol TypeInfo { get; } = type;
  public RefKind ReturnRefKind { get; } = returnRefKind;
  public bool HasGetter { get; } = hasGetter;
  public bool HasSetter { get; } = hasSetter;
  public bool IsConstMember { get; } = isConstMember;
  public bool IsReadOnlyInterfaceMember { get; } = isReadOnlyInterfaceMember;
  public bool RequiresNewModifier { get; } = requiresNewModifier;
  public RoMemberSignature Signature { get; }
    = RoMemberSignature.FromSymbol(underlyingSymbol);
}

internal sealed class RoIndexer(
    IPropertySymbol underlyingSymbol,
    INamedTypeSymbol declaringContainer,
    RoTypeSymbol type,
    IReadOnlyList<RoParameterInfo> parameters,
    bool hasGetter,
    bool hasSetter,
    bool isConstMember,
    bool isReadOnlyInterfaceMember,
    bool requiresNewModifier,
    RefKind returnRefKind = RefKind.None) : IRoIndexer {
  public string Name => underlyingSymbol.Name;
  public ISymbol UnderlyingSymbol => underlyingSymbol;
  public INamedTypeSymbol DeclaringContainer { get; } = declaringContainer;
  public IRoTypeSymbol Type => this.TypeInfo;
  public RoTypeSymbol TypeInfo { get; } = type;
  public RefKind ReturnRefKind { get; } = returnRefKind;
  public IReadOnlyList<RoParameterInfo> Parameters { get; } = parameters;
  public bool HasGetter { get; } = hasGetter;
  public bool HasSetter { get; } = hasSetter;
  public bool IsConstMember { get; } = isConstMember;
  public bool IsReadOnlyInterfaceMember { get; } = isReadOnlyInterfaceMember;
  public bool RequiresNewModifier { get; } = requiresNewModifier;
  public RoMemberSignature Signature { get; }
    = RoMemberSignature.CreateIndexer(parameters);
}
