using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;

using readOnly.generator;
using readOnly.util.enumerables;
using readOnly.util.symbols;

namespace readOnly.types;

internal sealed class RoImplementationEntry(
    IRoMember interfaceMember,
    IRoMember targetMember,
    bool castReturnToReadOnly,
    bool castSetterValueToTargetType,
    ImmutableArray<bool> castParametersToTargetType) {
  public IRoMember InterfaceMember { get; } = interfaceMember;
  public IRoMember TargetMember { get; } = targetMember;
  public bool CastReturnToReadOnly { get; } = castReturnToReadOnly;
  public bool CastSetterValueToTargetType { get; }
    = castSetterValueToTargetType;
  public ImmutableArray<bool> CastParametersToTargetType { get; }
    = castParametersToTargetType;
}

internal sealed class RoEnumerableBridge(
    RoTypeSymbol sourceElementType,
    RoTypeSymbol targetElementType,
    bool isCovariantlyConvertible) {
  public RoTypeSymbol SourceElementType { get; } = sourceElementType;
  public RoTypeSymbol TargetElementType { get; } = targetElementType;
  public bool IsCovariantlyConvertible { get; } = isCovariantlyConvertible;
}

internal enum RoComparisonInterfaceKind {
  EQUATABLE,
  COMPARABLE,
  COMPARER,
  EQUALITY_COMPARER,
}

internal sealed class RoInterfaceBridge(
    RoComparisonInterfaceKind kind,
    RoTypeSymbol targetElementType,
    RoTypeSymbol rootElementType) {
  public RoComparisonInterfaceKind Kind { get; } = kind;
  public RoTypeSymbol TargetElementType { get; } = targetElementType;
  public RoTypeSymbol RootElementType { get; } = rootElementType;
}

internal enum RoCollectionBridgeKind {
  ASYNC_ENUMERABLE,
  READ_ONLY_COLLECTION,
  READ_ONLY_SET,
  READ_ONLY_DICTIONARY,
}

internal sealed class RoCollectionBridge(
    RoCollectionBridgeKind kind,
    ImmutableArray<RoTypeSymbol> sourceTypeArgs,
    ImmutableArray<RoTypeSymbol> targetTypeArgs) {
  public RoCollectionBridgeKind Kind { get; } = kind;
  public ImmutableArray<RoTypeSymbol> SourceTypeArgs { get; } = sourceTypeArgs;
  public ImmutableArray<RoTypeSymbol> TargetTypeArgs { get; } = targetTypeArgs;
}

internal sealed class RoGeneratedTypeModel(
    RoContainer mutableContainer,
    RoContainer readOnlyContainer,
    IReadOnlyList<RoImplementationEntry> explicitImplementations,
    IReadOnlyList<RoEnumerableBridge>? enumerableBridges = null,
    IReadOnlyList<RoInterfaceBridge>? mutableInterfaceBridges = null,
    IReadOnlyList<RoInterfaceBridge>? readOnlyInterfaceBridges = null,
    IReadOnlyList<RoCollectionBridge>? collectionBridges = null) {
  public RoContainer MutableContainer { get; } = mutableContainer;
  public RoContainer ReadOnlyContainer { get; } = readOnlyContainer;
  public IReadOnlyList<RoImplementationEntry> ExplicitImplementations { get; }
    = explicitImplementations;
  public IReadOnlyList<RoEnumerableBridge> EnumerableBridges { get; }
    = enumerableBridges ?? [];
  public IReadOnlyList<RoInterfaceBridge> MutableInterfaceBridges { get; }
    = mutableInterfaceBridges ?? [];
  public IReadOnlyList<RoInterfaceBridge> ReadOnlyInterfaceBridges { get; }
    = readOnlyInterfaceBridges ?? [];
  public IReadOnlyList<RoCollectionBridge> CollectionBridges { get; }
    = collectionBridges ?? [];
}

internal sealed class RoContainerBuilder(Compilation? compilation = null) {
  private readonly Compilation? compilation_ = compilation;
  private readonly Dictionary<INamedTypeSymbol, RoGeneratedTypeModel> cache_
      = new(SymbolEqualityComparer.Default);
  private readonly Dictionary<INamedTypeSymbol, RoContainer> literalReadOnlyCache_
      = new(SymbolEqualityComparer.Default);
  private readonly HashSet<INamedTypeSymbol> visiting_
      = new(SymbolEqualityComparer.Default);
  private Dictionary<(string ConstName, int Arity), List<INamedTypeSymbol>>?
      generatedTypeIndex_;

  public RoGeneratedTypeModel Build(INamedTypeSymbol typeSymbol) {
    if (this.cache_.TryGetValue(typeSymbol, out var cached)) {
      return cached;
    }

    // Break any unexpected cycle cleanly.
    if (!this.visiting_.Add(typeSymbol)) {
      var emptyMutable = CreateEmptyContainer_(typeSymbol, false);
      var emptyReadOnly = CreateEmptyContainer_(typeSymbol, true);
      return new RoGeneratedTypeModel(emptyMutable, emptyReadOnly, []);
    }

    try {
      var model = this.BuildCore_(typeSymbol);
      this.cache_[typeSymbol] = model;
      return model;
    } finally {
      this.visiting_.Remove(typeSymbol);
    }
  }

  private RoGeneratedTypeModel BuildCore_(INamedTypeSymbol typeSymbol) {
    var isConstructedGeneric =
        typeSymbol.IsGenericType &&
        !SymbolEqualityComparer.Default.Equals(
            typeSymbol,
            typeSymbol.OriginalDefinition);

    var directParents = GetDirectBaseTypeAndInterfaces(typeSymbol).ToArray();
    var isExternallyVisible = typeSymbol.IsExternallyVisible();
    var mutableParentContainers = new List<IRoContainer>();
    var readOnlyParentContainers = new List<IRoContainer>();

    foreach (var parent in directParents) {
      if (parent.HasAttribute<GenerateReadOnlyAttribute>()) {
        var parentModel = this.Build(parent);
        mutableParentContainers.Add(parentModel.MutableContainer);

        var roParent = this.BuildReadOnlyViewOfParent_(
            parent,
            isExternallyVisible);
        if (roParent != null) {
          readOnlyParentContainers.Add(roParent);
        }
      } else if (!parent.Exists() &&
                 this.TryResolveGeneratedReadOnlyType(parent, typeSymbol) is { } resolvedMutable) {
        mutableParentContainers.Add(
            this.BuildLiteralReadOnlyInterfaceContainer_(resolvedMutable));

        var roParent = this.BuildReadOnlyViewOfParent_(
            resolvedMutable,
            isExternallyVisible);
        if (roParent != null) {
          readOnlyParentContainers.Add(roParent);
        }
      } else {
        var parentModel = BuildNonGeneratedParentModel_(parent);
        mutableParentContainers.Add(parentModel.MutableContainer);

        if (IsTypeAlreadyConst(parent) &&
            (!isExternallyVisible || parent.IsExternallyVisible())) {
          readOnlyParentContainers.Add(parentModel.ReadOnlyContainer);
        }
      }
    }

    var declaredMembers = GetDeclaredInstanceMembers(typeSymbol).ToArray();

    // 1. Build ReadOnlyContainer (IReadOnlySelf)
    var readOnlyInheritedMembers =
        CollectTransitiveMembers_(readOnlyParentContainers, includeMutable: false)
            .ToArray();
    var roInheritedSignatureSet = new HashSet<RoMemberSignature>(
        readOnlyInheritedMembers.Select(m => m.Signature));

    var readOnlyExplicitMembers =
        declaredMembers
            .WhereApplicableForConst(typeSymbol)
            .Select(m => {
              var roMember = CreateRoMember_(
                  m,
                  typeSymbol,
                  isReadOnlyInterface: true,
                  requiresNew: false);
              if (!roInheritedSignatureSet.Contains(roMember.Signature)) {
                return roMember;
              }

              return CreateRoMember_(
                  m,
                  typeSymbol,
                  isReadOnlyInterface: true,
                  requiresNew: true);
            })
            .ToArray();

    var readOnlyGeneratedMembers = new List<IRoMember>();
    if (!isConstructedGeneric && typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      var roSignatureSet = new HashSet<RoMemberSignature>(
          readOnlyExplicitMembers.Select(m => m.Signature));

      foreach (var group in readOnlyInheritedMembers.GroupBy(m => m.Signature)) {
        if (roSignatureSet.Contains(group.Key)) {
          continue;
        }

        var candidates = group.ToArray();
        if (GetDistinctSourceCount_(candidates) <= 1) {
          continue;
        }

        var winner = PickMostSpecificMember_(candidates);
        readOnlyGeneratedMembers.Add(
            CloneAsSynthesized_(
                winner,
                typeSymbol,
                isReadOnlyInterface: true,
                forceSetter: false));
      }
    }

    RoGeneratedTypeModel? origModel = null;
    Dictionary<ITypeParameterSymbol, ITypeSymbol>? substitutionMap = null;
    if (isConstructedGeneric) {
      origModel = this.Build(typeSymbol.OriginalDefinition);
      substitutionMap = BuildTypeParameterMap_(
          typeSymbol.OriginalDefinition,
          typeSymbol);

      var substitutedRoGenerated = origModel.ReadOnlyContainer.GeneratedMembers
          .Select(m => SubstituteMember_(m, typeSymbol, substitutionMap))
          .ToArray();
      if (substitutedRoGenerated.Length > 0) {
        readOnlyGeneratedMembers.AddRange(substitutedRoGenerated);
      }
    }

    var readOnlyContainer = new RoContainer(
        typeSymbol,
        typeSymbol.GetFullyQualifiedNamespace() ?? "",
        typeSymbol.GetConstInterfaceName(),
        isReadOnlyInterface: true,
        readOnlyParentContainers,
        readOnlyExplicitMembers,
        readOnlyGeneratedMembers,
        readOnlyInheritedMembers);

    // 2. Build MutableContainer (Self)
    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      mutableParentContainers.Add(readOnlyContainer);
    }

    var mutableExplicitMembers =
        declaredMembers
            .Select(m => CreateRoMember_(m, typeSymbol, isReadOnlyInterface: false, requiresNew: false))
            .ToArray();

    var mutableInheritedMembers =
        CollectTransitiveMembers_(mutableParentContainers, includeMutable: true)
            .ToArray();

    var mutableGeneratedMembers = new List<IRoMember>();
    var explicitImplementations = new List<RoImplementationEntry>();

    if (isConstructedGeneric && origModel != null && substitutionMap != null) {
      mutableGeneratedMembers.AddRange(
          origModel.MutableContainer.GeneratedMembers.Select(
              m => SubstituteMember_(m, typeSymbol, substitutionMap)));
    } else if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      var allInheritedAndReadOnlySelf =
          mutableInheritedMembers
              .Concat(readOnlyContainer.GetDeclaredAndGeneratedMembers())
              .GroupBy(m => (m.DeclaringContainer,
                             m.IsReadOnlyInterfaceMember,
                             m.KeepDeclaringTypeArgsMutable,
                             m.Signature))
              .Select(g => g.First())
              .ToArray();

      var groups = BuildCollisionGroups_(
          mutableExplicitMembers,
          allInheritedAndReadOnlySelf);

      var isInterface = typeSymbol.IsInterface();

      foreach (var group in groups) {
        var selfMember = group.FirstOrDefault(
            m => !m.IsReadOnlyInterfaceMember &&
                 SymbolEqualityComparer.Default.Equals(
                     m.DeclaringContainer,
                     typeSymbol));
        var hasSelf = selfMember != null;

        var readOnlySelfMembers = group.Where(
            m => m.IsReadOnlyInterfaceMember &&
                 SymbolEqualityComparer.Default.Equals(
                     m.DeclaringContainer,
                     typeSymbol))
            .ToArray();

        var externalMembers = group.Where(
            m => !SymbolEqualityComparer.Default.Equals(
                     m.DeclaringContainer,
                     typeSymbol))
            .ToArray();

        var needsDisambiguation =
            hasSelf
                ? externalMembers.Length > 0 || readOnlySelfMembers.Length > 0
                : GetDistinctLogicalSourceCount_(
                      externalMembers.Concat(readOnlySelfMembers)) > 1 ||
                  readOnlySelfMembers.Length > 0 &&
                  externalMembers.Any(e => !e.IsReadOnlyInterfaceMember);

        if (!needsDisambiguation) {
          continue;
        }

        IRoMember? targetMember = selfMember;
        if (targetMember == null) {
          var nonReadOnlyCandidates =
              externalMembers.Where(m => !m.IsReadOnlyInterfaceMember).ToArray();
          var pool = externalMembers.Length > 0
              ? externalMembers
              : group.ToArray();
          var winner = PickMostSpecificMember_(pool);

          var anyHasSetter = nonReadOnlyCandidates.OfType<IRoProperty>()
                                                  .Any(p => p.HasSetter);

          if (isInterface) {
            targetMember = CloneAsSynthesized_(
                winner,
                typeSymbol,
                isReadOnlyInterface: false,
                forceSetter: anyHasSetter);
            mutableGeneratedMembers.Add(targetMember);
          } else if (winner is IRoProperty && nonReadOnlyCandidates.Length > 0) {
            targetMember = CloneAsSynthesized_(
                winner,
                typeSymbol,
                isReadOnlyInterface: false,
                forceSetter: true);
            mutableGeneratedMembers.Add(targetMember);
          }
        }

        var interfaceMembersToImplement =
            readOnlySelfMembers.Concat(externalMembers).ToArray();

        if (targetMember != null) {
          foreach (var ifaceMember in interfaceMembersToImplement) {
            // Only emit explicit implementations for members that actually belong
            // to a base/readonly interface (or IReadOnlySelf).
            if (!ifaceMember.IsReadOnlyInterfaceMember &&
                !ifaceMember.DeclaringContainer.IsInterface()) {
              continue;
            }

            // For concrete/struct types, a base [GenerateReadOnly] class
            // already implements its own IReadOnly* interface. Re-emitting
            // it here would dispatch to shadowed (`new`) members on the
            // derived class.
            if (!isInterface &&
                !ifaceMember.DeclaringContainer.IsInterface() &&
                !SymbolEqualityComparer.Default.Equals(
                    ifaceMember.DeclaringContainer,
                    typeSymbol)) {
              continue;
            }

            explicitImplementations.Add(
                CreateImplementationEntry_(ifaceMember, targetMember));
          }
        }
      }
    }

    var enumerableBridges = !isConstructedGeneric &&
                            typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()
        ? this.CollectEnumerableBridges_(typeSymbol, readOnlyParentContainers)
        : [];

    var (mutableInterfaceBridges, readOnlyInterfaceBridges) =
        !isConstructedGeneric &&
        typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()
            ? this.CollectComparisonBridges_(
                typeSymbol,
                directParents,
                mutableParentContainers,
                readOnlyParentContainers)
            : ((IReadOnlyList<RoInterfaceBridge>) [], (IReadOnlyList<RoInterfaceBridge>) []);

    var collectionBridges = !isConstructedGeneric &&
                            typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()
        ? this.CollectCollectionBridges_(typeSymbol)
        : [];

    var mutableContainer = new RoContainer(
        typeSymbol,
        typeSymbol.GetFullyQualifiedNamespace() ?? "",
        typeSymbol.Name,
        isReadOnlyInterface: false,
        mutableParentContainers,
        mutableExplicitMembers,
        mutableGeneratedMembers,
        mutableInheritedMembers);

    return new RoGeneratedTypeModel(
        mutableContainer,
        readOnlyContainer,
        explicitImplementations,
        enumerableBridges,
        mutableInterfaceBridges,
        readOnlyInterfaceBridges,
        collectionBridges);
  }

  private static RoGeneratedTypeModel BuildNonGeneratedParentModel_(
      INamedTypeSymbol parent) {
    var members = parent.ParseMembers()
        .Select(m => CreateRoMember_(m, parent, isReadOnlyInterface: false, requiresNew: false))
        .ToArray();
    var container = new RoContainer(
        parent,
        parent.GetFullyQualifiedNamespace() ?? "",
        parent.Name,
        isReadOnlyInterface: false,
        [],
        members,
        [],
        []);

    var roMembers = members
        .Where(m => m.UnderlyingSymbol.IsApplicableForConst(parent))
        .Select(m => CreateRoMember_(m.UnderlyingSymbol, parent, isReadOnlyInterface: true, requiresNew: false))
        .ToArray();
    var roContainer = new RoContainer(
        parent,
        parent.GetFullyQualifiedNamespace() ?? "",
        parent.Name,
        isReadOnlyInterface: true,
        [],
        roMembers,
        [],
        []);

    return new RoGeneratedTypeModel(container, roContainer, []);
  }

  private static RoContainer CreateEmptyContainer_(
      INamedTypeSymbol symbol,
      bool isReadOnlyInterface)
    => new(symbol,
           symbol.GetFullyQualifiedNamespace() ?? "",
           isReadOnlyInterface ? symbol.GetConstInterfaceName() : symbol.Name,
           isReadOnlyInterface,
           [],
           [],
           [],
           []);

  internal static IEnumerable<ISymbol> GetDeclaredInstanceMembers(
      INamedTypeSymbol typeSymbol) {
    // For interfaces/structs/classes: get members declared on this type,
    // plus any non-[GenerateReadOnly] base class members (excluding overridden
    // base members so overrides aren't duplicated).
    var seenOverrides = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
    var current = typeSymbol;
    while (current != null) {
      var isSelf = SymbolEqualityComparer.Default.Equals(current, typeSymbol);
      if (!isSelf && current.HasAttribute<GenerateReadOnlyAttribute>()) {
        break;
      }

      foreach (var member in current.ParseMembersDeclaredOnly()) {
        if (seenOverrides.Contains(member)) {
          continue;
        }

        if (member is IPropertySymbol prop && prop.OverriddenProperty != null) {
          seenOverrides.Add(prop.OverriddenProperty);
        } else if (member is IMethodSymbol method &&
                   method.OverriddenMethod != null) {
          seenOverrides.Add(method.OverriddenMethod);
        }

        yield return member;
      }

      current = current.BaseType;
    }
  }

  private static IEnumerable<IRoMember> CollectTransitiveMembers_(
      IReadOnlyList<IRoContainer> directParents,
      bool includeMutable) {
    var visitedContainers =
        new HashSet<(INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable)>(
            new ContainerKeyComparer());
    var stack = new Stack<IRoContainer>(directParents.Reverse());

    while (stack.Count > 0) {
      var current = stack.Pop();
      if (!visitedContainers.Add((current.Symbol,
                                  current.IsReadOnlyInterface,
                                  current.KeepDeclaringTypeArgsMutable))) {
        continue;
      }

      foreach (var member in current.GetDeclaredAndGeneratedMembers()) {
        if (!includeMutable && !member.IsReadOnlyInterfaceMember &&
            !IsTypeAlreadyConst(current.Symbol)) {
          continue;
        }

        yield return member;
      }

      for (var i = current.ParentTypes.Count - 1; i >= 0; --i) {
        var parent = current.ParentTypes[i];
        if (!includeMutable && !parent.IsReadOnlyInterface &&
            !IsTypeAlreadyConst(parent.Symbol)) {
          continue;
        }

        stack.Push(parent);
      }
    }
  }

  private List<List<IRoMember>> BuildCollisionGroups_(
      IReadOnlyList<IRoMember> selfMembers,
      IReadOnlyList<IRoMember> inheritedMembers) {
    var exactGroups = new Dictionary<RoMemberSignature, List<IRoMember>>();

    foreach (var member in selfMembers.Concat(inheritedMembers)) {
      if (!exactGroups.TryGetValue(member.Signature, out var list)) {
        list = [];
        exactGroups[member.Signature] = list;
      }

      list.Add(member);
    }

    var groupList = exactGroups.Values.ToList();
    var merged = new bool[groupList.Count];
    var result = new List<List<IRoMember>>();

    for (var i = 0; i < groupList.Count; ++i) {
      if (merged[i]) {
        continue;
      }

      var currentGroup = new List<IRoMember>(groupList[i]);
      merged[i] = true;

      // Merge CRTP / ReadOnly-paired narrowing overloads that share
      // (Kind, Name, TypeParameterCount, ParameterCount) and OriginalDefinition.
      var rep = currentGroup[0];
      if (rep.Signature.Parameters.Length > 0) {
        var changed = true;
        while (changed) {
          changed = false;
          for (var j = i + 1; j < groupList.Count; ++j) {
            if (merged[j]) {
              continue;
            }

            var candidate = groupList[j][0];
            if (this.ShouldMergeNarrowingGroup_(currentGroup, groupList[j])) {
              currentGroup.AddRange(groupList[j]);
              merged[j] = true;
              changed = true;
            }
          }
        }
      }

      result.Add(currentGroup);
    }

    return result;
  }

  private bool ShouldMergeNarrowingGroup_(
      List<IRoMember> lhsGroup,
      List<IRoMember> rhsGroup) {
    var lhs = lhsGroup[0];
    var rhs = rhsGroup[0];
    if (lhs.Signature.Kind != rhs.Signature.Kind ||
        lhs.Signature.TypeParameterCount != rhs.Signature.TypeParameterCount ||
        lhs.Signature.Parameters.Length != rhs.Signature.Parameters.Length ||
        !string.Equals(lhs.Signature.Name, rhs.Signature.Name, StringComparison.Ordinal)) {
      return false;
    }

    // Must share OriginalDefinition (CRTP / paired mutable+readonly), or one
    // of the members is a self-declared/synthesized member that subsumes the other.
    var sharesOriginalDef = lhsGroup.Any(l =>
        rhsGroup.Any(r =>
            SymbolEqualityComparer.Default.Equals(
                l.UnderlyingSymbol.OriginalDefinition,
                r.UnderlyingSymbol.OriginalDefinition)));

    var combined = lhsGroup.Concat(rhsGroup).ToArray();
    var hasWinner = this.TryPickSubsumingWinner_(combined, out _);
    if (!hasWinner) {
      return false;
    }

    return sharesOriginalDef ||
           lhsGroup.Any(m => !m.IsReadOnlyInterfaceMember) &&
           rhsGroup.Any(m => !m.IsReadOnlyInterfaceMember) &&
           SharesAnyOriginalDefinition_(combined);
  }

  private static bool SharesAnyOriginalDefinition_(IRoMember[] members) {
    for (var i = 0; i < members.Length; ++i) {
      for (var j = i + 1; j < members.Length; ++j) {
        if (SymbolEqualityComparer.Default.Equals(
                members[i].UnderlyingSymbol.OriginalDefinition,
                members[j].UnderlyingSymbol.OriginalDefinition)) {
          return true;
        }
      }
    }

    return false;
  }

  private bool TryPickSubsumingWinner_(
      IReadOnlyList<IRoMember> members,
      out IRoMember winner) {
    // Prefer non-ReadOnlyInterfaceMember candidates when types are equally specific.
    var ordered = members
        .OrderBy(m => m.IsReadOnlyInterfaceMember ? 1 : 0)
        .ToArray();

    foreach (var candidate in ordered) {
      if (ordered.All(other => this.Subsumes_(candidate, other))) {
        winner = candidate;
        return true;
      }
    }

    winner = ordered[0];
    return false;
  }

  private IRoMember PickMostSpecificMember_(
      IReadOnlyList<IRoMember> members) {
    if (this.TryPickSubsumingWinner_(members, out var winner)) {
      return winner;
    }

    // Fallback: pick non-readonly candidate with deepest interface/type hierarchy.
    return members
        .OrderBy(m => m.IsReadOnlyInterfaceMember ? 1 : 0)
        .ThenByDescending(m => GetReturnTypeSymbol_(m).AllInterfaces.Length)
        .First();
  }

  private bool Subsumes_(IRoMember specific, IRoMember general) {
    if (ReferenceEquals(specific, general)) {
      return true;
    }

    if (specific.Signature.Kind != general.Signature.Kind ||
        specific.Signature.TypeParameterCount != general.Signature.TypeParameterCount ||
        specific.Signature.Parameters.Length != general.Signature.Parameters.Length) {
      return false;
    }

    var specificReturn = GetReturnRoType_(specific);
    var generalReturn = GetReturnRoType_(general);
    if (!this.IsRoTypeConvertibleTo_(specificReturn, generalReturn)) {
      return false;
    }

    var specificParams = GetParameterInfos_(specific);
    var generalParams = GetParameterInfos_(general);
    for (var i = 0; i < specificParams.Count; ++i) {
      var sp = specificParams[i];
      var gp = generalParams[i];
      if (sp.RefKind != gp.RefKind) {
        return false;
      }

      var sameType = SymbolEqualityComparer.Default.Equals(
                         sp.Type.TypeSymbol,
                         gp.Type.TypeSymbol) &&
                     sp.Type.MakeConst == gp.Type.MakeConst;
      if (sameType) {
        continue;
      }

      if (gp.RefKind is not (RefKind.None or RefKind.In or RefKind.Out)) {
        return false;
      }

      if (!this.IsRoTypeConvertibleTo_(sp.Type, gp.Type)) {
        return false;
      }
    }

    return true;
  }

  private RoImplementationEntry CreateImplementationEntry_(
      IRoMember ifaceMember,
      IRoMember targetMember) {
    var ifaceReturn = GetReturnRoType_(ifaceMember);
    var castReturn = ifaceMember.IsReadOnlyInterfaceMember &&
                     ifaceReturn.TypeSymbol.IsCastNeeded(
                         ifaceReturn.SymbolForAttributeChecks);

    var castSetter = false;
    if (ifaceMember is IRoProperty { HasSetter: true } ifaceProp &&
        targetMember is IRoProperty targetProp) {
      var ifacePropType = (RoTypeSymbol) ifaceProp.Type;
      var targetPropType = (RoTypeSymbol) targetProp.Type;
      castSetter = !this.IsRoTypeConvertibleTo_(ifacePropType, targetPropType);
    }

    var ifaceParams = GetParameterInfos_(ifaceMember);
    var targetParams = GetParameterInfos_(targetMember);
    var castParams = ImmutableArray.CreateBuilder<bool>(ifaceParams.Count);
    for (var i = 0; i < ifaceParams.Count; ++i) {
      var ip = ifaceParams[i].Type;
      var tp = targetParams[i].Type;
      castParams.Add(!this.IsRoTypeConvertibleTo_(ip, tp));
    }

    return new RoImplementationEntry(
        ifaceMember,
        targetMember,
        castReturn,
        castSetter,
        castParams.MoveToImmutable());
  }

  private bool IsRoTypeConvertibleTo_(
      RoTypeSymbol source,
      RoTypeSymbol target) {
    var srcSym = source.TypeSymbol.WithNullableAnnotation(NullableAnnotation.None);
    var tgtSym = target.TypeSymbol.WithNullableAnnotation(NullableAnnotation.None);

    if (SymbolEqualityComparer.Default.Equals(srcSym, tgtSym)) {
      if (source.MakeConst == target.MakeConst ||
          srcSym is ITypeParameterSymbol) {
        return true;
      }

      if (!source.MakeConst && target.MakeConst) {
        if (!ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(
                srcSym,
                null,
                this.compilation_) ||
            srcSym.HasAttribute<GenerateReadOnlyAttribute>() ||
            srcSym.HasBuiltInReadOnlyType(out _, out _, this.compilation_)) {
          return true;
        }
      } else {
        return !ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(
            srcSym,
            null,
            this.compilation_);
      }
    }

    if (source.MakeConst && !target.MakeConst) {
      return false;
    }

    if (!SymbolEqualityComparer.Default.Equals(srcSym, tgtSym) &&
        IsSymbolAssignableTo_(srcSym, tgtSym)) {
      return !target.MakeConst ||
             tgtSym.HasAttribute<GenerateReadOnlyAttribute>();
    }

    if (srcSym is INamedTypeSymbol { IsGenericType: true } srcNamed &&
        tgtSym is INamedTypeSymbol { IsGenericType: true } tgtNamed &&
        SymbolEqualityComparer.Default.Equals(
            srcNamed.OriginalDefinition,
            tgtNamed.OriginalDefinition)) {
      var typeParams = srcNamed.OriginalDefinition.TypeParameters;
      for (var i = 0; i < typeParams.Length; ++i) {
        var variance = typeParams[i].Variance;
        var srcArg = new RoTypeSymbol(srcNamed.TypeArguments[i], source.MakeConst);
        var tgtArg = new RoTypeSymbol(tgtNamed.TypeArguments[i], target.MakeConst);
        if (variance == VarianceKind.Out) {
          if (!this.IsRoTypeConvertibleTo_(srcArg, tgtArg)) {
            return false;
          }
        } else if (variance == VarianceKind.In) {
          if (!this.IsRoTypeConvertibleTo_(tgtArg, srcArg)) {
            return false;
          }
        } else if (!SymbolEqualityComparer.Default.Equals(
                       srcArg.TypeSymbol,
                       tgtArg.TypeSymbol) ||
                   srcArg.MakeConst != tgtArg.MakeConst) {
          return false;
        }
      }

      return true;
    }

    return false;
  }

  private static bool IsSymbolAssignableTo_(
      ITypeSymbol source,
      ITypeSymbol target) {
    if (SymbolEqualityComparer.Default.Equals(source, target)) {
      return true;
    }

    if (target.TypeKind == TypeKind.Interface) {
      return source.AllInterfaces.Any(
          i => SymbolEqualityComparer.Default.Equals(
              i.WithNullableAnnotation(NullableAnnotation.None),
              target));
    }

    var current = source.BaseType;
    while (current != null) {
      if (SymbolEqualityComparer.Default.Equals(
              current.WithNullableAnnotation(NullableAnnotation.None),
              target)) {
        return true;
      }

      current = current.BaseType;
    }

    return false;
  }

  private static int GetDistinctSourceCount_(IEnumerable<IRoMember> members)
    => members
       .Select(m => (m.DeclaringContainer,
                     m.IsReadOnlyInterfaceMember,
                     m.KeepDeclaringTypeArgsMutable))
       .Distinct(new ContainerKeyComparer())
       .Count();

  private int GetDistinctLogicalSourceCount_(IEnumerable<IRoMember> members)
    => members
       .Select(m => this.GetLogicalContainerKey_(m))
       .Distinct(new LogicalContainerKeyComparer())
       .Count();

  private (INamedTypeSymbol Origin, string TypeArgsKey)
      GetLogicalContainerKey_(IRoMember member) {
    var container = member.DeclaringContainer;
    var resolved = !container.Exists()
        ? (this.TryResolveGeneratedReadOnlyType(container) ?? container)
        : container;

    if (!resolved.IsGenericType) {
      return (resolved.OriginalDefinition, "");
    }

    var applyReadOnly =
        member.IsReadOnlyInterfaceMember && !member.KeepDeclaringTypeArgsMutable;
    var argsKey = string.Join(
        ",",
        resolved.TypeArguments.Select(arg => FormatTypeKey_(arg, applyReadOnly)));
    return (resolved.OriginalDefinition, argsKey);
  }

  private static string FormatTypeKey_(ITypeSymbol arg, bool applyReadOnly) {
    if (arg is INamedTypeSymbol named && named.IsGenericType) {
      var isConst = applyReadOnly &&
                    named.HasAttribute<GenerateReadOnlyAttribute>();
      var baseName = isConst ? named.GetConstInterfaceName() : named.Name;
      if (applyReadOnly &&
          arg.HasBuiltInReadOnlyType(out var builtInName, out _)) {
        baseName = builtInName;
      }

      var args = string.Join(
          ",",
          named.TypeArguments.Select(a => FormatTypeKey_(a, applyReadOnly)));
      return $"{named.GetFullyQualifiedNamespace()}.{baseName}<{args}>";
    }

    var useConst = applyReadOnly &&
                   arg.HasAttribute<GenerateReadOnlyAttribute>();
    var name = useConst ? arg.GetConstInterfaceName() : arg.Name;
    return $"{arg.GetFullyQualifiedNamespace()}.{name}";
  }

  private static IRoMember CreateRoMember_(
      ISymbol symbol,
      INamedTypeSymbol declaringContainer,
      bool isReadOnlyInterface,
      bool requiresNew) {
    switch (symbol) {
      case IPropertySymbol { IsIndexer: true } indexer: {
        var origParams = indexer.OriginalDefinition.Parameters;
        var parameters = indexer.Parameters
            .Select((p, i) => CreateParameterInfo_(
                        p,
                        origParams[i],
                        declaringContainer,
                        isReadOnlyInterface,
                        isConstMember: isReadOnlyInterface))
            .ToArray();
        var refKind = GetReturnRefKind_(
            indexer.ReturnsByRef,
            indexer.ReturnsByRefReadonly,
            isReadOnlyInterface);
        var origType = indexer.OriginalDefinition.Type;
        var keepMutable = HasKeepMutableType_(indexer.Type, indexer) ||
                          HasKeepMutableType_(origType, indexer.OriginalDefinition);
        return new RoIndexer(
            indexer,
            declaringContainer,
            new RoTypeSymbol(indexer.Type, isReadOnlyInterface && !keepMutable, indexer),
            parameters,
            indexer.GetMethod != null,
            !isReadOnlyInterface && indexer.SetMethod != null,
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNew,
            refKind);
      }
      case IPropertySymbol property: {
        var refKind = GetReturnRefKind_(
            property.ReturnsByRef,
            property.ReturnsByRefReadonly,
            isReadOnlyInterface);
        var origType = property.OriginalDefinition.Type;
        var keepMutable = HasKeepMutableType_(property.Type, property) ||
                          HasKeepMutableType_(origType, property.OriginalDefinition);
        return new RoProperty(
            property,
            declaringContainer,
            new RoTypeSymbol(property.Type, isReadOnlyInterface && !keepMutable, property),
            property.GetMethod != null,
            !isReadOnlyInterface && property.SetMethod != null,
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNew,
            refKind);
      }
      case IMethodSymbol method: {
        var origParams = method.OriginalDefinition.Parameters;
        var parameters = method.Parameters
            .Select((p, i) => CreateParameterInfo_(
                        p,
                        origParams[i],
                        declaringContainer,
                        isReadOnlyInterface,
                        isConstMember: isReadOnlyInterface))
            .ToArray();
        var refKind = GetReturnRefKind_(
            method.ReturnsByRef,
            method.ReturnsByRefReadonly,
            isReadOnlyInterface);
        var origRetType = method.OriginalDefinition.ReturnType;
        var keepMutable = HasKeepMutableType_(method.ReturnType, method) ||
                          HasKeepMutableType_(origRetType, method.OriginalDefinition);
        return new RoMethod(
            method,
            declaringContainer,
            new RoTypeSymbol(method.ReturnType, isReadOnlyInterface && !keepMutable, method),
            parameters,
            method.TypeParameters,
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNew,
            refKind);
      }
      default:
        throw new ArgumentOutOfRangeException(nameof(symbol));
    }
  }

  private static RefKind GetReturnRefKind_(
      bool returnsByRef,
      bool returnsByRefReadonly,
      bool isReadOnlyInterface) {
    if (returnsByRefReadonly || (isReadOnlyInterface && returnsByRef)) {
      return RefKind.RefReadOnly;
    }

    if (returnsByRef) {
      return RefKind.Ref;
    }

    return RefKind.None;
  }

  private static RoParameterInfo CreateParameterInfo_(
      IParameterSymbol parameter,
      IParameterSymbol originalParameter,
      INamedTypeSymbol declaringContainer,
      bool isReadOnlyInterface,
      bool isConstMember) {
    var makeParamConst = false;
    var keepMutable = HasKeepMutableType_(parameter.Type, parameter) ||
                      HasKeepMutableType_(originalParameter.Type, originalParameter);
    if (isReadOnlyInterface &&
        !keepMutable &&
        parameter.Type is not ITypeParameterSymbol &&
        (parameter.RefKind == RefKind.Out ||
         (originalParameter.Type is ITypeParameterSymbol origTp &&
          SymbolEqualityComparer.Default.Equals(
              origTp.ContainingSymbol,
              declaringContainer.OriginalDefinition)))) {
      makeParamConst = true;
    }

    return new RoParameterInfo(
        parameter,
        parameter.Name,
        new RoTypeSymbol(parameter.Type, makeParamConst, parameter),
        parameter.RefKind,
        parameter.IsParams,
        parameter.HasExplicitDefaultValue,
        parameter.HasExplicitDefaultValue
            ? parameter.ExplicitDefaultValue
            : null);
  }

  private static IRoMember CloneAsSynthesized_(
      IRoMember template,
      INamedTypeSymbol declaringContainer,
      bool isReadOnlyInterface,
      bool forceSetter) {
    switch (template) {
      case RoIndexer indexer:
        return new RoIndexer(
            (IPropertySymbol) indexer.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                indexer.Type.TypeSymbol,
                isReadOnlyInterface,
                indexer.TypeInfo.SymbolForAttributeChecks),
            indexer.Parameters,
            indexer.HasGetter,
            !isReadOnlyInterface && (forceSetter || indexer.HasSetter),
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNewModifier: true,
            indexer.ReturnRefKind);
      case RoProperty prop:
        return new RoProperty(
            (IPropertySymbol) prop.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                prop.Type.TypeSymbol,
                isReadOnlyInterface,
                prop.TypeInfo.SymbolForAttributeChecks),
            prop.HasGetter,
            !isReadOnlyInterface && (forceSetter || prop.HasSetter),
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNewModifier: true,
            prop.ReturnRefKind);
      case RoMethod method:
        return new RoMethod(
            (IMethodSymbol) method.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                method.ReturnType.TypeSymbol,
                isReadOnlyInterface,
                method.ReturnTypeInfo.SymbolForAttributeChecks),
            method.Parameters,
            method.TypeParameters,
            isReadOnlyInterface,
            isReadOnlyInterface,
            requiresNewModifier: true,
            method.ReturnRefKind);
      default:
        throw new ArgumentOutOfRangeException(nameof(template));
    }
  }

  private static Dictionary<ITypeParameterSymbol, ITypeSymbol>
      BuildTypeParameterMap_(
          INamedTypeSymbol openType,
          INamedTypeSymbol constructedType) {
    var dict = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(
        SymbolEqualityComparer.Default);
    for (var i = 0; i < openType.TypeParameters.Length; ++i) {
      dict[openType.TypeParameters[i]] = constructedType.TypeArguments[i];
    }
    return dict;
  }

  private static bool HasKeepMutableType_(
      ITypeSymbol typeSymbol,
      ISymbol? symbolForChecks)
    => symbolForChecks?.HasAttribute<KeepMutableTypeAttribute>() == true ||
       typeSymbol.HasAttribute<KeepMutableTypeAttribute>();

  private IRoMember SubstituteMember_(
      IRoMember member,
      INamedTypeSymbol declaringContainer,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map,
      bool keepTypeParamTypesMutable = false,
      bool keepDeclaringTypeArgsMutable = false) {
    var effectiveKeepDeclaringArgs =
        member.KeepDeclaringTypeArgsMutable || keepDeclaringTypeArgsMutable;
    switch (member) {
      case RoIndexer indexer: {
        var (subType, subMakeConst) = this.SubstituteTypeWithConst_(
            indexer.Type.TypeSymbol,
            indexer.Type.MakeConst,
            indexer.TypeInfo.SymbolForAttributeChecks,
            map,
            keepTypeParamTypesMutable);
        var subParams = indexer.Parameters
            .Select(p => this.SubstituteParameter_(
                        p,
                        indexer.IsReadOnlyInterfaceMember,
                        map,
                        keepTypeParamTypesMutable))
            .ToArray();
        return new RoIndexer(
            (IPropertySymbol) indexer.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subType,
                subMakeConst,
                indexer.TypeInfo.SymbolForAttributeChecks),
            subParams,
            indexer.HasGetter,
            indexer.HasSetter,
            indexer.IsConstMember,
            indexer.IsReadOnlyInterfaceMember,
            indexer.RequiresNewModifier,
            indexer.ReturnRefKind,
            effectiveKeepDeclaringArgs);
      }
      case RoProperty prop: {
        var (subType, subMakeConst) = this.SubstituteTypeWithConst_(
            prop.Type.TypeSymbol,
            prop.Type.MakeConst,
            prop.TypeInfo.SymbolForAttributeChecks,
            map,
            keepTypeParamTypesMutable);
        return new RoProperty(
            (IPropertySymbol) prop.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subType,
                subMakeConst,
                prop.TypeInfo.SymbolForAttributeChecks),
            prop.HasGetter,
            prop.HasSetter,
            prop.IsConstMember,
            prop.IsReadOnlyInterfaceMember,
            prop.RequiresNewModifier,
            prop.ReturnRefKind,
            effectiveKeepDeclaringArgs);
      }
      case RoMethod method: {
        var (subRet, subRetMakeConst) = this.SubstituteTypeWithConst_(
            method.ReturnType.TypeSymbol,
            method.ReturnType.MakeConst,
            method.ReturnTypeInfo.SymbolForAttributeChecks,
            map,
            keepTypeParamTypesMutable);
        var subParams = method.Parameters
            .Select(p => this.SubstituteParameter_(
                        p,
                        method.IsReadOnlyInterfaceMember,
                        map,
                        keepTypeParamTypesMutable))
            .ToArray();
        return new RoMethod(
            (IMethodSymbol) method.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subRet,
                subRetMakeConst,
                method.ReturnTypeInfo.SymbolForAttributeChecks),
            subParams,
            method.TypeParameters,
            method.IsConstMember,
            method.IsReadOnlyInterfaceMember,
            method.RequiresNewModifier,
            method.ReturnRefKind,
            effectiveKeepDeclaringArgs);
      }
      default:
        return member;
    }
  }

  private (ITypeSymbol Type, bool MakeConst) SubstituteTypeWithConst_(
      ITypeSymbol origType,
      bool origMakeConst,
      ISymbol? symbolForChecks,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map,
      bool keepTypeParamTypesMutable) {
    if (keepTypeParamTypesMutable && origMakeConst) {
      if (origType is ITypeParameterSymbol) {
        return (this.SubstituteType_(origType, map), false);
      }

      if (this.TrySubstituteLiteralReadOnlyType_(
              origType,
              symbolForChecks,
              map,
              out var literalSubType)) {
        return (literalSubType, false);
      }
    }

    var subType = this.SubstituteType_(origType, map);
    if (origType is ITypeParameterSymbol tp &&
        HasKeepMutableType_(tp, symbolForChecks)) {
      return (subType, false);
    }

    return (subType, origMakeConst);
  }

  private bool TrySubstituteLiteralReadOnlyType_(
      ITypeSymbol type,
      ISymbol? symbolForChecks,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map,
      out ITypeSymbol result) {
    if (HasKeepMutableType_(type, symbolForChecks)) {
      result = this.SubstituteType_(type, map);
      return true;
    }

    if (type is ITypeParameterSymbol) {
      result = this.SubstituteType_(type, map);
      return true;
    }

    if (type.IsPrimitive(out _) ||
        type.IsString() ||
        type.TypeKind == TypeKind.Dynamic ||
        type.SpecialType is SpecialType.System_Void or SpecialType.System_Object or SpecialType.System_Decimal) {
      result = type;
      return true;
    }

    if (type is INamedTypeSymbol named &&
        (named.IsType(typeof(ReadOnlySpan<>)) ||
         named.IsType(typeof(ReadOnlyMemory<>)))) {
      result = this.SubstituteType_(named, map);
      return true;
    }

    if (type is IArrayTypeSymbol array && this.compilation_ != null) {
      if (this.TrySubstituteLiteralReadOnlyType_(
              array.ElementType,
              null,
              map,
              out var elemResult)) {
        result = this.compilation_.CreateArrayTypeSymbol(elemResult, array.Rank)
            .WithNullableAnnotation(array.NullableAnnotation);
        return true;
      }

      result = type;
      return false;
    }

    if (type.IsTuple(out var tupleElements) && this.compilation_ != null) {
      var elems = tupleElements.ToArray();
      var newTypes = ImmutableArray.CreateBuilder<ITypeSymbol>(elems.Length);
      var newNames = ImmutableArray.CreateBuilder<string?>(elems.Length);
      foreach (var e in elems) {
        if (!this.TrySubstituteLiteralReadOnlyType_(e.Type, null, map, out var subE)) {
          result = type;
          return false;
        }
        newTypes.Add(subE);
        newNames.Add(e.IsExplicitlyNamedTupleElement ? e.Name : null);
      }

      result = this.compilation_.CreateTupleTypeSymbol(
          newTypes.MoveToImmutable(),
          newNames.MoveToImmutable());
      return true;
    }

    if (this.compilation_ != null &&
        type is INamedTypeSymbol { IsGenericType: true } generic &&
        generic.HasBuiltInReadOnlyType(out _, out _, this.compilation_) &&
        TryConvertToExistingReadOnlySymbol_(generic, this.compilation_, out var roBuiltIn) &&
        roBuiltIn is INamedTypeSymbol roBuiltInNamed) {
      result = this.SubstituteType_(roBuiltInNamed, map);
      return true;
    }

    if (type is INamedTypeSymbol { IsGenericType: true } constGeneric &&
        (constGeneric.IsType(typeof(IEnumerable<>)) ||
         constGeneric.IsType(typeof(IReadOnlyList<>)) ||
         constGeneric.IsType(typeof(IReadOnlyCollection<>)) ||
         constGeneric.IsType(typeof(IReadOnlyDictionary<,>)) ||
         constGeneric.IsType(typeof(Nullable<>)) ||
         IsTypeAlreadyConst(constGeneric))) {
      var args = new ITypeSymbol[constGeneric.TypeArguments.Length];
      for (var i = 0; i < args.Length; ++i) {
        if (!this.TrySubstituteLiteralReadOnlyType_(
                constGeneric.TypeArguments[i],
                constGeneric.TypeParameters[i],
                map,
                out args[i])) {
          result = type;
          return false;
        }
      }

      result = constGeneric.OriginalDefinition
          .Construct(args)
          .WithNullableAnnotation(constGeneric.NullableAnnotation);
      return true;
    }

    if (type is INamedTypeSymbol nonGen &&
        !nonGen.HasAttribute<GenerateReadOnlyAttribute>() &&
        !nonGen.IsGenericType) {
      result = nonGen;
      return true;
    }

    result = type;
    return false;
  }

  private RoParameterInfo SubstituteParameter_(
      RoParameterInfo parameter,
      bool isReadOnlyInterfaceMember,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map,
      bool keepTypeParamTypesMutable = false) {
    var origType = parameter.Type.TypeSymbol;
    ITypeSymbol subType;
    bool makeConst;
    if (origType is ITypeParameterSymbol origTp) {
      subType = this.SubstituteType_(origType, map);
      makeConst = parameter.Type.MakeConst;
      if (keepTypeParamTypesMutable ||
          HasKeepMutableType_(origTp, parameter.Type.SymbolForAttributeChecks)) {
        makeConst = false;
      } else if (!makeConst &&
                 isReadOnlyInterfaceMember &&
                 subType is not ITypeParameterSymbol) {
        makeConst = true;
      }
    } else {
      (subType, makeConst) = this.SubstituteTypeWithConst_(
          origType,
          parameter.Type.MakeConst,
          parameter.Type.SymbolForAttributeChecks,
          map,
          keepTypeParamTypesMutable);
    }

    return new RoParameterInfo(
        parameter.Symbol,
        parameter.Name,
        new RoTypeSymbol(
            subType,
            makeConst,
            parameter.Type.SymbolForAttributeChecks),
        parameter.RefKind,
        parameter.IsParams,
        parameter.HasExplicitDefaultValue,
        parameter.ExplicitDefaultValue);
  }

  private ITypeSymbol SubstituteType_(
      ITypeSymbol type,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map) {
    if (type is ITypeParameterSymbol tp && map.TryGetValue(tp, out var repl)) {
      return tp.NullableAnnotation == NullableAnnotation.Annotated
          ? repl.WithNullableAnnotation(NullableAnnotation.Annotated)
          : repl;
    }

    if (type is IArrayTypeSymbol array && this.compilation_ != null) {
      var elemSub = this.SubstituteType_(array.ElementType, map);
      if (!SymbolEqualityComparer.Default.Equals(elemSub, array.ElementType)) {
        return this.compilation_.CreateArrayTypeSymbol(elemSub, array.Rank)
            .WithNullableAnnotation(array.NullableAnnotation);
      }
      return type;
    }

    if (type is INamedTypeSymbol { IsGenericType: true } named &&
        named.TypeArguments.Length > 0) {
      var args = named.TypeArguments.Select(a => this.SubstituteType_(a, map))
                      .ToArray();
      return named.OriginalDefinition
                  .Construct(args)
                  .WithNullableAnnotation(named.NullableAnnotation);
    }

    return type;
  }

  private static RoTypeSymbol GetReturnRoType_(IRoMember member)
    => member switch {
        RoMethod m   => m.ReturnTypeInfo,
        RoProperty p => p.TypeInfo,
        RoIndexer i  => i.TypeInfo,
        _            => throw new ArgumentOutOfRangeException(nameof(member))
    };

  private static ITypeSymbol GetReturnTypeSymbol_(IRoMember member)
    => GetReturnRoType_(member).TypeSymbol;

  private static IReadOnlyList<RoParameterInfo> GetParameterInfos_(
      IRoMember member)
    => member switch {
        IRoMethod m  => m.Parameters,
        IRoIndexer i => i.Parameters,
        _            => []
    };

  public static IEnumerable<INamedTypeSymbol> GetDirectBaseTypeAndInterfaces(
      INamedTypeSymbol symbol) {
    var baseType = FindEffectiveBaseType_(symbol);
    if (baseType != null) {
      yield return baseType;
    }

    foreach (var iface in symbol.Interfaces.Where(i => IsValidParentType(symbol, i))) {
      yield return iface;
    }
  }

  private static INamedTypeSymbol? FindEffectiveBaseType_(
      INamedTypeSymbol symbol) {
    var directBase = symbol.BaseType;
    if (!IsValidParentType(symbol, directBase)) {
      return null;
    }

    for (var cursor = directBase;
         cursor != null && IsValidParentType(symbol, cursor);
         cursor = cursor.BaseType) {
      if (cursor.HasAttribute<GenerateReadOnlyAttribute>() ||
          IsTypeAlreadyConst(cursor)) {
        return cursor;
      }
    }

    return directBase;
  }

  public static bool IsValidParentType(
      INamedTypeSymbol symbol,
      INamedTypeSymbol? parentSymbol) {
    if (parentSymbol == null) {
      return false;
    }

    if (parentSymbol.IsType<object>() || parentSymbol.IsType<ValueType>()) {
      return false;
    }

    if (parentSymbol.Name == symbol.GetConstInterfaceName() &&
        parentSymbol.Arity == symbol.Arity &&
        parentSymbol.GetFullyQualifiedNamespace() ==
        symbol.GetFullyQualifiedNamespace()) {
      return false;
    }

    return !(parentSymbol.IsType(typeof(IEquatable<>)) &&
             !symbol.IsInterface() &&
             SymbolEqualityComparer.Default.Equals(
                 parentSymbol.TypeArguments[0]
                             .WithNullableAnnotation(NullableAnnotation.None),
                 symbol));
  }

  public static bool IsTypeAlreadyConst(INamedTypeSymbol typeSymbol) {
    if (!typeSymbol.Exists()) {
      return false;
    }

    if (IsIntrinsicReadOnlyInterface_(typeSymbol)) {
      return true;
    }

    foreach (var parsedMember in util.types.TypeInfoParser.ParseMembers(typeSymbol)) {
      var (parseStatus, memberSymbol) = parsedMember;
      if (parseStatus ==
          util.types.TypeInfoParser.ParseStatus
                                   .NOT_A_FIELD_OR_PROPERTY_OR_METHOD) {
        continue;
      }

      if (memberSymbol.DeclaredAccessibility is not (Accessibility.Public
          or Accessibility.Internal)) {
        continue;
      }

      if (memberSymbol is IFieldSymbol) {
        continue;
      }

      if (memberSymbol is IPropertySymbol { IsReadOnly: true }) {
        continue;
      }

      if (memberSymbol is IMethodSymbol &&
          (memberSymbol.Name.StartsWith("get_", StringComparison.Ordinal) ||
           memberSymbol.HasAttribute<ConstAttribute>())) {
        continue;
      }

      return false;
    }

    return GetDirectBaseTypeAndInterfaces(typeSymbol).All(IsTypeAlreadyConst);
  }

  public INamedTypeSymbol? TryResolveGeneratedReadOnlyType(
      INamedTypeSymbol symbol,
      INamedTypeSymbol? contextSymbol = null) {
    if (this.compilation_ == null ||
        symbol.Exists() ||
        !symbol.Name.StartsWith(ReadOnlyTypeGeneratorUtil.PREFIX,
                                StringComparison.Ordinal)) {
      return null;
    }

    if (this.generatedTypeIndex_ == null) {
      this.generatedTypeIndex_ = new();
      CollectGeneratedTypes_(
          this.compilation_.Assembly.GlobalNamespace,
          this.generatedTypeIndex_);
    }

    if (!this.generatedTypeIndex_.TryGetValue(
            (symbol.Name, symbol.Arity),
            out var candidates) ||
        candidates.Count == 0) {
      return null;
    }

    INamedTypeSymbol? match = null;
    if (!symbol.ContainingNamespace.IsGlobalNamespace) {
      var targetNs = symbol.ContainingNamespace.GetFullyQualifiedNamespace();
      match = candidates.FirstOrDefault(
          c => string.Equals(
              c.GetFullyQualifiedNamespace(),
              targetNs,
              StringComparison.Ordinal));
    }

    if (match == null && contextSymbol != null) {
      var contextNs = contextSymbol.GetFullyQualifiedNamespace();
      match = candidates.FirstOrDefault(
          c => string.Equals(
              c.GetFullyQualifiedNamespace(),
              contextNs,
              StringComparison.Ordinal));
    }

    if (match == null && candidates.Count == 1) {
      match = candidates[0];
    }

    if (match == null) {
      return null;
    }

    if (symbol.Arity == 0) {
      return match;
    }

    var resolvedArgs = new ITypeSymbol[symbol.TypeArguments.Length];
    for (var i = 0; i < resolvedArgs.Length; ++i) {
      var arg = symbol.TypeArguments[i];
      if (arg is INamedTypeSymbol argNamed &&
          !argNamed.Exists() &&
          this.TryResolveGeneratedReadOnlyType(argNamed, contextSymbol) is
              { } resolvedArg) {
        resolvedArgs[i] = resolvedArg;
      } else {
        resolvedArgs[i] = arg;
      }
    }

    return match.Construct(resolvedArgs);
  }

  public INamedTypeSymbol? ResolveParentForReadOnlyBaseList(
      INamedTypeSymbol parent,
      INamedTypeSymbol childSymbol) {
    if (parent.HasAttribute<GenerateReadOnlyAttribute>() ||
        IsTypeAlreadyConst(parent)) {
      return parent;
    }

    return !parent.Exists()
        ? this.TryResolveGeneratedReadOnlyType(parent, childSymbol)
        : null;
  }

  private static void CollectGeneratedTypes_(
      INamespaceSymbol ns,
      Dictionary<(string ConstName, int Arity), List<INamedTypeSymbol>> index) {
    foreach (var memberType in ns.GetTypeMembers()) {
      CollectGeneratedTypesRecursive_(memberType, index);
    }

    foreach (var childNs in ns.GetNamespaceMembers()) {
      CollectGeneratedTypes_(childNs, index);
    }
  }

  private static void CollectGeneratedTypesRecursive_(
      INamedTypeSymbol type,
      Dictionary<(string ConstName, int Arity), List<INamedTypeSymbol>> index) {
    if (type.HasAttribute<GenerateReadOnlyAttribute>()) {
      var key = (type.GetConstInterfaceName(), type.Arity);
      if (!index.TryGetValue(key, out var list)) {
        list = [];
        index[key] = list;
      }
      list.Add(type);
    }

    foreach (var nested in type.GetTypeMembers()) {
      CollectGeneratedTypesRecursive_(nested, index);
    }
  }

  private RoContainer BuildLiteralReadOnlyInterfaceContainer_(
      INamedTypeSymbol mutableEquiv) {
    if (this.literalReadOnlyCache_.TryGetValue(mutableEquiv, out var cached)) {
      return cached;
    }

    var origModel = this.Build(mutableEquiv.OriginalDefinition);
    if (!mutableEquiv.IsGenericType ||
        SymbolEqualityComparer.Default.Equals(
            mutableEquiv,
            mutableEquiv.OriginalDefinition)) {
      return origModel.ReadOnlyContainer;
    }

    var map = BuildTypeParameterMap_(
        mutableEquiv.OriginalDefinition,
        mutableEquiv);
    var subExplicit = origModel.ReadOnlyContainer.ExplicitMembers
        .Select(m => SubstituteMember_(
                    m,
                    mutableEquiv,
                    map,
                    keepTypeParamTypesMutable: true,
                    keepDeclaringTypeArgsMutable: true))
        .ToArray();
    var subGenerated = origModel.ReadOnlyContainer.GeneratedMembers
        .Select(m => SubstituteMember_(
                    m,
                    mutableEquiv,
                    map,
                    keepTypeParamTypesMutable: true,
                    keepDeclaringTypeArgsMutable: true))
        .ToArray();

    var subParents = new List<IRoContainer>();
    foreach (var origParent in origModel.ReadOnlyContainer.ParentTypes) {
      var subParentSym = (INamedTypeSymbol) this.SubstituteType_(origParent.Symbol, map);
      if (subParentSym.HasAttribute<GenerateReadOnlyAttribute>()) {
        subParents.Add(this.BuildLiteralReadOnlyInterfaceContainer_(subParentSym));
      } else {
        var nonGenRo = BuildNonGeneratedParentModel_(subParentSym).ReadOnlyContainer;
        subParents.Add(new RoContainer(
            nonGenRo.Symbol,
            nonGenRo.Namespace,
            nonGenRo.Name,
            nonGenRo.IsReadOnlyInterface,
            nonGenRo.ParentTypes,
            nonGenRo.ExplicitMembers,
            nonGenRo.GeneratedMembers,
            nonGenRo.InheritedMembers,
            keepDeclaringTypeArgsMutable: true));
      }
    }

    var container = new RoContainer(
        mutableEquiv,
        mutableEquiv.GetFullyQualifiedNamespace() ?? "",
        mutableEquiv.GetConstInterfaceName(),
        isReadOnlyInterface: true,
        subParents,
        subExplicit,
        subGenerated,
        [],
        keepDeclaringTypeArgsMutable: true);
    this.literalReadOnlyCache_[mutableEquiv] = container;
    return container;
  }

  private RoContainer? BuildReadOnlyViewOfParent_(
      INamedTypeSymbol parent,
      bool isChildExternallyVisible) {
    if (isChildExternallyVisible && !parent.IsExternallyVisible()) {
      return null;
    }

    if (!parent.IsGenericType || this.compilation_ == null) {
      return this.Build(parent).ReadOnlyContainer;
    }

    var origDef = parent.OriginalDefinition;
    var transformedArgs = new ITypeSymbol[parent.TypeArguments.Length];
    var changed = false;
    for (var i = 0; i < parent.TypeArguments.Length; ++i) {
      var arg = parent.TypeArguments[i];
      if (!origDef.TypeParameters[i].HasAttribute<KeepMutableTypeAttribute>() &&
          TryConvertToExistingReadOnlySymbol_(arg, this.compilation_, out var converted)) {
        transformedArgs[i] = converted;
        changed = true;
      } else {
        transformedArgs[i] = arg;
      }
    }

    var effectiveParent = changed ? origDef.Construct(transformedArgs) : parent;
    return this.Build(effectiveParent).ReadOnlyContainer;
  }

  private static bool TryConvertToExistingReadOnlySymbol_(
      ITypeSymbol type,
      Compilation compilation,
      out ITypeSymbol converted) {
    if (type.HasAttribute<KeepMutableTypeAttribute>()) {
      converted = type;
      return false;
    }

    if (type.IsTuple(out var tupleElements)) {
      var tupleElementArray = tupleElements.ToArray();
      var changed = false;
      var newTypes = ImmutableArray.CreateBuilder<ITypeSymbol>(tupleElementArray.Length);
      var newNames = ImmutableArray.CreateBuilder<string?>(tupleElementArray.Length);
      foreach (var elem in tupleElementArray) {
        if (TryConvertToExistingReadOnlySymbol_(elem.Type, compilation, out var c)) {
          newTypes.Add(c);
          changed = true;
        } else {
          newTypes.Add(elem.Type);
        }
        newNames.Add(elem.IsExplicitlyNamedTupleElement ? elem.Name : null);
      }

      if (changed) {
        converted = compilation.CreateTupleTypeSymbol(
            newTypes.MoveToImmutable(),
            newNames.MoveToImmutable());
        return true;
      }

      converted = type;
      return false;
    }

    if (type is INamedTypeSymbol named &&
        named.HasBuiltInReadOnlyType(out _, out _, compilation)) {
      INamedTypeSymbol? targetDef = null;
      if (named.IsType(typeof(ISet<>)) ||
          named.IsType(typeof(HashSet<>)) ||
          named.IsType(typeof(SortedSet<>))) {
        targetDef = compilation.GetTypeByMetadataName(
            "System.Collections.Generic.IReadOnlySet`1");
      } else if (named.IsType(typeof(IList<>)) || named.IsType(typeof(List<>))) {
        targetDef = compilation.GetTypeByMetadataName(
            "System.Collections.Generic.IReadOnlyList`1");
      } else if (named.IsType(typeof(ICollection<>))) {
        targetDef = compilation.GetTypeByMetadataName(
            "System.Collections.Generic.IReadOnlyCollection`1");
      } else if (named.IsType(typeof(IDictionary<,>)) ||
                 named.IsType(typeof(Dictionary<,>))) {
        targetDef = compilation.GetTypeByMetadataName(
            "System.Collections.Generic.IReadOnlyDictionary`2");
      } else if (named.IsType(typeof(Memory<>))) {
        targetDef = compilation.GetTypeByMetadataName("System.ReadOnlyMemory`1");
      } else if (named.IsType(typeof(Span<>))) {
        targetDef = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
      }

      if (targetDef != null) {
        var args = new ITypeSymbol[named.TypeArguments.Length];
        for (var i = 0; i < args.Length; ++i) {
          TryConvertToExistingReadOnlySymbol_(
              named.TypeArguments[i],
              compilation,
              out args[i]);
        }

        converted = targetDef.Construct(args)
            .WithNullableAnnotation(named.NullableAnnotation);
        return true;
      }
    }

    if (type is INamedTypeSymbol { IsGenericType: true } generic) {
      var args = new ITypeSymbol[generic.TypeArguments.Length];
      var changed = false;
      for (var i = 0; i < args.Length; ++i) {
        var origArg = generic.TypeArguments[i];
        if (!generic.OriginalDefinition.TypeParameters[i]
                .HasAttribute<KeepMutableTypeAttribute>() &&
            TryConvertToExistingReadOnlySymbol_(origArg, compilation, out var c)) {
          args[i] = c;
          changed = true;
        } else {
          args[i] = origArg;
        }
      }

      if (changed) {
        converted = generic.OriginalDefinition.Construct(args)
            .WithNullableAnnotation(generic.NullableAnnotation);
        return true;
      }
    }

    converted = type;
    return false;
  }

  private List<RoEnumerableBridge> CollectEnumerableBridges_(
      INamedTypeSymbol typeSymbol,
      IReadOnlyList<IRoContainer> readOnlyParentContainers) {
    var mutableElements = typeSymbol.AllInterfaces
        .Where(i => i.IsType(typeof(IEnumerable<>)))
        .Select(i => i.TypeArguments[0])
        .ToArray();
    if (mutableElements.Length == 0) {
      return [];
    }

    var bridges = new List<RoEnumerableBridge>();
    var seenKeys = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);

    foreach (var parent in GetDirectBaseTypeAndInterfaces(typeSymbol)) {
      if (!parent.IsGenericType) {
        continue;
      }

      var hasDirectReadOnly = false;
      INamedTypeSymbol effectiveParent = parent;
      if (!parent.Exists() &&
          this.TryResolveGeneratedReadOnlyType(parent, typeSymbol) is { } resolved) {
        effectiveParent = resolved;
        hasDirectReadOnly = true;
      } else if (!parent.HasAttribute<GenerateReadOnlyAttribute>() &&
                 !IsTypeAlreadyConst(parent)) {
        continue;
      }

      // Check whether this parent transforms any of its own type arguments in IReadOnlySelf.
      var origDef = effectiveParent.OriginalDefinition;
      var anyArgChanges = false;
      for (var i = 0; i < effectiveParent.TypeArguments.Length; ++i) {
        if (!origDef.TypeParameters[i].HasAttribute<KeepMutableTypeAttribute>() &&
            ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(
                effectiveParent.TypeArguments[i],
                origDef.TypeParameters[i],
                this.compilation_)) {
          anyArgChanges = true;
          break;
        }
      }

      if (!anyArgChanges) {
        continue;
      }

      var map = BuildTypeParameterMap_(origDef, effectiveParent);
      var enumerableIfaces = origDef.Yield()
          .Concat(origDef.AllInterfaces)
          .Where(i => i.IsType(typeof(IEnumerable<>)));

      foreach (var origEnum in enumerableIfaces) {
        var origElem = origEnum.TypeArguments[0];
        var srcElem = SubstituteType_(origElem, map);
        var origTp = origElem as ITypeParameterSymbol;
        if (!ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(
                srcElem,
                origTp,
                this.compilation_)) {
          continue;
        }

        if (origTp?.HasAttribute<KeepMutableTypeAttribute>() == true) {
          continue;
        }

        if (hasDirectReadOnly &&
            !mutableElements.Any(m => SymbolEqualityComparer.Default.Equals(m, srcElem))) {
          continue;
        }

        if (seenKeys.Add(srcElem)) {
          var isCovariantRef = srcElem.IsReferenceType &&
                               !srcElem.HasBuiltInReadOnlyType(out _, out _, this.compilation_);
          bridges.Add(new RoEnumerableBridge(
                          new RoTypeSymbol(srcElem, makeConst: false),
                          new RoTypeSymbol(srcElem, makeConst: true, origTp),
                          isCovariantRef));
        }
      }
    }

    return bridges;
  }

  private static bool IsIntrinsicReadOnlyInterface_(INamedTypeSymbol typeSymbol)
    => typeSymbol.IsType<IComparable>() ||
       typeSymbol.IsType(typeof(IComparable<>)) ||
       typeSymbol.IsType(typeof(IEquatable<>)) ||
       typeSymbol.IsType<IFormattable>() ||
       typeSymbol.IsType<IServiceProvider>() ||
       typeSymbol.IsType<System.Collections.IEnumerable>() ||
       typeSymbol.IsType<System.Collections.IComparer>() ||
       typeSymbol.IsType<System.Collections.IEqualityComparer>() ||
       typeSymbol.IsType(typeof(IEnumerable<>)) ||
       typeSymbol.IsType(typeof(IComparer<>)) ||
       typeSymbol.IsType(typeof(IEqualityComparer<>)) ||
       typeSymbol.IsType(typeof(IReadOnlyCollection<>)) ||
       typeSymbol.IsType(typeof(IReadOnlyList<>)) ||
       typeSymbol.IsType(typeof(IReadOnlyDictionary<,>)) ||
       IsMetadataType_(typeSymbol, "System", "ISpanFormattable", 0) ||
       IsMetadataType_(typeSymbol, "System", "IUtf8SpanFormattable", 0) ||
       IsMetadataType_(typeSymbol, "System.Collections.Generic", "IReadOnlySet", 1) ||
       IsMetadataType_(typeSymbol, "System.Collections.Generic", "IAsyncEnumerable", 1);

  private static bool IsMetadataType_(
      INamedTypeSymbol symbol,
      string ns,
      string name,
      int arity)
    => symbol.Arity == arity &&
       symbol.Name == name &&
       symbol.GetFullyQualifiedNamespace() == ns;

  private static bool TryGetComparisonKind_(
      INamedTypeSymbol symbol,
      out RoComparisonInterfaceKind kind) {
    if (symbol.IsType(typeof(IEquatable<>))) {
      kind = RoComparisonInterfaceKind.EQUATABLE;
      return true;
    }

    if (symbol.IsType(typeof(IComparable<>))) {
      kind = RoComparisonInterfaceKind.COMPARABLE;
      return true;
    }

    if (symbol.IsType(typeof(IComparer<>))) {
      kind = RoComparisonInterfaceKind.COMPARER;
      return true;
    }

    if (symbol.IsType(typeof(IEqualityComparer<>))) {
      kind = RoComparisonInterfaceKind.EQUALITY_COMPARER;
      return true;
    }

    kind = default;
    return false;
  }

  private (IReadOnlyList<RoInterfaceBridge> Mutable, IReadOnlyList<RoInterfaceBridge> ReadOnly)
      CollectComparisonBridges_(
          INamedTypeSymbol typeSymbol,
          INamedTypeSymbol[] directParents,
          IReadOnlyList<IRoContainer> mutableParentContainers,
          IReadOnlyList<IRoContainer> readOnlyParentContainers) {
    var roTargetsByKind = this.CollectComparisonElements_(
        readOnlyParentContainers,
        typeSymbol);
    var allMutableParentsOnly = mutableParentContainers
        .Where(c => !c.IsReadOnlyInterface || c.KeepDeclaringTypeArgsMutable)
        .ToArray();
    var mutableTargetsByKind = this.CollectComparisonElements_(
        allMutableParentsOnly,
        typeSymbol);

    var roBridges = new List<RoInterfaceBridge>();
    var mutableBridges = new List<RoInterfaceBridge>();

    foreach (var kind in Enum.GetValues(typeof(RoComparisonInterfaceKind))
                             .Cast<RoComparisonInterfaceKind>()) {
      roTargetsByKind.TryGetValue(kind, out var roTargets);
      roTargets ??= [];
      mutableTargetsByKind.TryGetValue(kind, out var mutableTargets);
      mutableTargets ??= [];

      var allTargets = new List<RoTypeSymbol>(roTargets);
      foreach (var mt in mutableTargets) {
        if (!allTargets.Any(t => RoTypeKeyEquals_(t, mt))) {
          allTargets.Add(mt);
        }
      }

      if (allTargets.Count <= 1) {
        continue;
      }

      var rootTarget = allTargets
          .OrderBy(t => t.MakeConst ? 0 : 1)
          .ThenBy(t => t.TypeSymbol.AllInterfaces.Length)
          .FirstOrDefault(
              candidate => allTargets.All(
                  t => RoTypeKeyEquals_(t, candidate) ||
                       this.IsRoTypeConvertibleTo_(t, candidate)));
      if (rootTarget == null) {
        continue;
      }

      var alreadyBridgedInMutable = new List<RoTypeSymbol>();
      var alreadyBridgedInRo = new List<RoTypeSymbol>();
      foreach (var parent in directParents) {
        if (parent.HasAttribute<GenerateReadOnlyAttribute>() &&
            !this.visiting_.Contains(parent)) {
          var parentModel = this.Build(parent);
          foreach (var b in parentModel.MutableInterfaceBridges.Where(b => b.Kind == kind)) {
            alreadyBridgedInMutable.Add(b.TargetElementType);
          }
          foreach (var b in parentModel.ReadOnlyInterfaceBridges.Where(b => b.Kind == kind)) {
            alreadyBridgedInRo.Add(b.TargetElementType);
            alreadyBridgedInMutable.Add(b.TargetElementType);
          }
        }
      }

      var kindRoBridges = new List<RoInterfaceBridge>();
      if (typeSymbol.IsInterface() &&
          roTargets.Any(t => RoTypeKeyEquals_(t, rootTarget))) {
        foreach (var target in roTargets) {
          if (RoTypeKeyEquals_(target, rootTarget) ||
              alreadyBridgedInRo.Any(b => RoTypeKeyEquals_(b, target))) {
            continue;
          }

          kindRoBridges.Add(new RoInterfaceBridge(kind, target, rootTarget));
        }
      }

      foreach (var target in allTargets) {
        if (RoTypeKeyEquals_(target, rootTarget) ||
            alreadyBridgedInMutable.Any(b => RoTypeKeyEquals_(b, target)) ||
            kindRoBridges.Any(b => RoTypeKeyEquals_(b.TargetElementType, target))) {
          continue;
        }

        if (!typeSymbol.IsInterface() &&
            HasDirectComparisonImplementation_(typeSymbol, kind, target.TypeSymbol)) {
          continue;
        }

        mutableBridges.Add(new RoInterfaceBridge(kind, target, rootTarget));
      }

      roBridges.AddRange(kindRoBridges);
    }

    return (mutableBridges, roBridges);
  }

  private static bool HasDirectComparisonImplementation_(
      INamedTypeSymbol typeSymbol,
      RoComparisonInterfaceKind kind,
      ITypeSymbol targetType) {
    var cleanTarget = targetType.WithNullableAnnotation(NullableAnnotation.None);
    bool HasMethod(string name, int paramCount)
      => typeSymbol.GetMembers(name).OfType<IMethodSymbol>().Any(
          m => m.Parameters.Length == paramCount &&
               m.Parameters.All(p => SymbolEqualityComparer.Default.Equals(
                   p.Type.WithNullableAnnotation(NullableAnnotation.None),
                   cleanTarget)));

    return kind switch {
        RoComparisonInterfaceKind.EQUATABLE         => HasMethod("Equals", 1),
        RoComparisonInterfaceKind.COMPARABLE        => HasMethod("CompareTo", 1),
        RoComparisonInterfaceKind.COMPARER          => HasMethod("Compare", 2),
        RoComparisonInterfaceKind.EQUALITY_COMPARER => HasMethod("Equals", 2) &&
                                                       HasMethod("GetHashCode", 1),
        _ => false,
    };
  }

  private Dictionary<RoComparisonInterfaceKind, List<RoTypeSymbol>> CollectComparisonElements_(
      IReadOnlyList<IRoContainer> roots,
      INamedTypeSymbol contextSymbol) {
    var result = new Dictionary<RoComparisonInterfaceKind, List<RoTypeSymbol>>();
    var visited = new HashSet<(INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable)>(
        new ContainerKeyComparer());
    var stack = new Stack<(IRoContainer Container, bool KeepMutableArgs)>(
        roots.Reverse().Select(r => (r, r.KeepDeclaringTypeArgsMutable)));

    while (stack.Count > 0) {
      var (current, keepMutableArgs) = stack.Pop();
      var effectiveKeep = keepMutableArgs || current.KeepDeclaringTypeArgsMutable;
      if (!visited.Add((current.Symbol, current.IsReadOnlyInterface, effectiveKeep))) {
        continue;
      }

      if (TryGetComparisonKind_(current.Symbol, out var kind)) {
        var rawArg = current.Symbol.TypeArguments[0];
        RoTypeSymbol item;
        if (rawArg is INamedTypeSymbol rawNamed &&
            !rawNamed.Exists() &&
            this.TryResolveGeneratedReadOnlyType(rawNamed, contextSymbol) is { } resolved) {
          item = new RoTypeSymbol(resolved, makeConst: true);
        } else {
          var makeConst = current.IsReadOnlyInterface && !effectiveKeep;
          item = new RoTypeSymbol(rawArg, makeConst);
        }

        if (!result.TryGetValue(kind, out var list)) {
          list = [];
          result[kind] = list;
        }
        if (!list.Any(existing => RoTypeKeyEquals_(existing, item))) {
          list.Add(item);
        }
      }

      for (var i = current.ParentTypes.Count - 1; i >= 0; --i) {
        stack.Push((current.ParentTypes[i], effectiveKeep));
      }
    }

    return result;
  }

  private List<RoCollectionBridge> CollectCollectionBridges_(
      INamedTypeSymbol typeSymbol) {
    var bridges = new List<RoCollectionBridge>();
    var seen = new HashSet<(RoCollectionBridgeKind Kind, ITypeSymbol First, ITypeSymbol? Second)>();
    var directParents = GetDirectBaseTypeAndInterfaces(typeSymbol).ToArray();

    foreach (var parent in directParents) {
      if (parent.HasAttribute<GenerateReadOnlyAttribute>() &&
          !this.visiting_.Contains(parent)) {
        var parentModel = this.Build(parent);
        foreach (var pb in parentModel.CollectionBridges) {
          seen.Add((pb.Kind,
                    pb.SourceTypeArgs[0].TypeSymbol,
                    pb.SourceTypeArgs.Length > 1 ? pb.SourceTypeArgs[1].TypeSymbol : null));
        }
      }
    }

    foreach (var parent in directParents) {
      if (!parent.IsGenericType) {
        continue;
      }

      INamedTypeSymbol effectiveParent = parent;
      if (!parent.Exists() &&
          this.TryResolveGeneratedReadOnlyType(parent, typeSymbol) is { } resolved) {
        effectiveParent = resolved;
      } else if (!parent.HasAttribute<GenerateReadOnlyAttribute>() &&
                 !IsTypeAlreadyConst(parent)) {
        continue;
      }

      var origDef = effectiveParent.OriginalDefinition;
      var anyArgChanges = false;
      for (var i = 0; i < effectiveParent.TypeArguments.Length; ++i) {
        if (!origDef.TypeParameters[i].HasAttribute<KeepMutableTypeAttribute>() &&
            ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(
                effectiveParent.TypeArguments[i],
                origDef.TypeParameters[i],
                this.compilation_)) {
          anyArgChanges = true;
          break;
        }
      }

      if (!anyArgChanges) {
        continue;
      }

      var map = BuildTypeParameterMap_(origDef, effectiveParent);
      var allIfaces = origDef.Yield().Concat(origDef.AllInterfaces);
      foreach (var origIface in allIfaces) {
        RoCollectionBridgeKind kind;
        if (IsMetadataType_(origIface, "System.Collections.Generic", "IAsyncEnumerable", 1)) {
          kind = RoCollectionBridgeKind.ASYNC_ENUMERABLE;
        } else if (origIface.IsType(typeof(IReadOnlyCollection<>))) {
          kind = RoCollectionBridgeKind.READ_ONLY_COLLECTION;
        } else if (IsMetadataType_(origIface, "System.Collections.Generic", "IReadOnlySet", 1)) {
          kind = RoCollectionBridgeKind.READ_ONLY_SET;
        } else if (origIface.IsType(typeof(IReadOnlyDictionary<,>))) {
          kind = RoCollectionBridgeKind.READ_ONLY_DICTIONARY;
        } else {
          continue;
        }

        var args = origIface.TypeArguments;
        var src0 = this.SubstituteType_(args[0], map);
        var origTp0 = args[0] as ITypeParameterSymbol;
        var changes0 = origTp0?.HasAttribute<KeepMutableTypeAttribute>() != true &&
                       ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(src0, origTp0, this.compilation_);

        if (kind == RoCollectionBridgeKind.READ_ONLY_DICTIONARY) {
          var src1 = this.SubstituteType_(args[1], map);
          var origTp1 = args[1] as ITypeParameterSymbol;
          var changes1 = origTp1?.HasAttribute<KeepMutableTypeAttribute>() != true &&
                         ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(src1, origTp1, this.compilation_);
          if (!changes0 && !changes1) {
            continue;
          }

          if (seen.Add((kind, src0, src1))) {
            bridges.Add(new RoCollectionBridge(
                kind,
                [new RoTypeSymbol(src0, false), new RoTypeSymbol(src1, false)],
                [new RoTypeSymbol(src0, changes0, origTp0), new RoTypeSymbol(src1, changes1, origTp1)]));
          }
        } else if (changes0 && seen.Add((kind, src0, null))) {
          bridges.Add(new RoCollectionBridge(
              kind,
              [new RoTypeSymbol(src0, false)],
              [new RoTypeSymbol(src0, true, origTp0)]));
        }
      }
    }

    return bridges;
  }

  private static bool RoTypeKeyEquals_(RoTypeSymbol x, RoTypeSymbol y)
    => SymbolEqualityComparer.Default.Equals(
           x.TypeSymbol.WithNullableAnnotation(NullableAnnotation.None),
           y.TypeSymbol.WithNullableAnnotation(NullableAnnotation.None)) &&
       (x.MakeConst == y.MakeConst ||
        !ReadOnlyConversionBuilder.TypeChangesUnderReadOnly_(x.TypeSymbol, null));

  private sealed class ContainerKeyComparer
      : IEqualityComparer<(INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable)> {
    public bool Equals(
        (INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable) x,
        (INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable) y)
      => x.IsReadOnly == y.IsReadOnly &&
         x.KeepDeclaringTypeArgsMutable == y.KeepDeclaringTypeArgsMutable &&
         SymbolEqualityComparer.Default.Equals(x.Symbol, y.Symbol);

    public int GetHashCode(
        (INamedTypeSymbol Symbol, bool IsReadOnly, bool KeepDeclaringTypeArgsMutable) obj) {
      unchecked {
        var hash = SymbolEqualityComparer.Default.GetHashCode(obj.Symbol);
        hash = (hash * 397) ^ obj.IsReadOnly.GetHashCode();
        hash = (hash * 397) ^ obj.KeepDeclaringTypeArgsMutable.GetHashCode();
        return hash;
      }
    }
  }

  private sealed class LogicalContainerKeyComparer
      : IEqualityComparer<(INamedTypeSymbol Origin, string TypeArgsKey)> {
    public bool Equals(
        (INamedTypeSymbol Origin, string TypeArgsKey) x,
        (INamedTypeSymbol Origin, string TypeArgsKey) y)
      => string.Equals(x.TypeArgsKey, y.TypeArgsKey, StringComparison.Ordinal) &&
         SymbolEqualityComparer.Default.Equals(x.Origin, y.Origin);

    public int GetHashCode((INamedTypeSymbol Origin, string TypeArgsKey) obj) {
      unchecked {
        return (SymbolEqualityComparer.Default.GetHashCode(obj.Origin) * 397) ^
               StringComparer.Ordinal.GetHashCode(obj.TypeArgsKey);
      }
    }
  }
}
