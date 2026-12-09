using System.Collections.Generic;

using Microsoft.CodeAnalysis;

namespace readOnly.types;

internal interface IRoContainer {
  INamedTypeSymbol Symbol { get; }
  string Namespace { get; }
  string Name { get; }
  bool IsReadOnlyInterface { get; }
  bool KeepDeclaringTypeArgsMutable { get; }

  IReadOnlyList<IRoContainer> ParentTypes { get; }

  IReadOnlyList<IRoMember> ExplicitMembers { get; }
  IReadOnlyList<IRoMember> GeneratedMembers { get; }
  IReadOnlyList<IRoMember> InheritedMembers { get; }
}

internal sealed class RoContainer(
    INamedTypeSymbol symbol,
    string @namespace,
    string name,
    bool isReadOnlyInterface,
    IReadOnlyList<IRoContainer> parentTypes,
    IReadOnlyList<IRoMember> explicitMembers,
    IReadOnlyList<IRoMember> generatedMembers,
    IReadOnlyList<IRoMember> inheritedMembers,
    bool keepDeclaringTypeArgsMutable = false) : IRoContainer {
  public INamedTypeSymbol Symbol { get; } = symbol;
  public string Namespace { get; } = @namespace;
  public string Name { get; } = name;
  public bool IsReadOnlyInterface { get; } = isReadOnlyInterface;
  public bool KeepDeclaringTypeArgsMutable { get; }
    = keepDeclaringTypeArgsMutable;
  public IReadOnlyList<IRoContainer> ParentTypes { get; } = parentTypes;
  public IReadOnlyList<IRoMember> ExplicitMembers { get; } = explicitMembers;
  public IReadOnlyList<IRoMember> GeneratedMembers { get; } = generatedMembers;
  public IReadOnlyList<IRoMember> InheritedMembers { get; } = inheritedMembers;
}