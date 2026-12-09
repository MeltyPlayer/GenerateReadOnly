using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;

using readOnly.generator;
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

internal sealed class RoGeneratedTypeModel(
    RoContainer mutableContainer,
    RoContainer readOnlyContainer,
    IReadOnlyList<RoImplementationEntry> explicitImplementations) {
  public RoContainer MutableContainer { get; } = mutableContainer;
  public RoContainer ReadOnlyContainer { get; } = readOnlyContainer;
  public IReadOnlyList<RoImplementationEntry> ExplicitImplementations { get; }
    = explicitImplementations;
}

internal sealed class RoContainerBuilder {
  private readonly Dictionary<INamedTypeSymbol, RoGeneratedTypeModel> cache_
      = new(SymbolEqualityComparer.Default);
  private readonly HashSet<INamedTypeSymbol> visiting_
      = new(SymbolEqualityComparer.Default);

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
    var parentModels = new List<RoGeneratedTypeModel>(directParents.Length);
    foreach (var parent in directParents) {
      if (parent.HasAttribute<GenerateReadOnlyAttribute>()) {
        parentModels.Add(this.Build(parent));
      } else {
        parentModels.Add(BuildNonGeneratedParentModel_(parent));
      }
    }

    var declaredMembers = GetDeclaredInstanceMembers(typeSymbol).ToArray();

    // 1. Build ReadOnlyContainer (IReadOnlySelf)
    var isExternallyVisible = typeSymbol.IsExternallyVisible();
    var readOnlyParentContainers = new List<IRoContainer>();
    foreach (var (parentSymbol, parentModel) in directParents.Zip(
                 parentModels,
                 (s, m) => (s, m))) {
      if ((parentSymbol.HasAttribute<GenerateReadOnlyAttribute>() ||
           IsTypeAlreadyConst(parentSymbol)) &&
          (!isExternallyVisible || parentSymbol.IsExternallyVisible())) {
        readOnlyParentContainers.Add(parentModel.ReadOnlyContainer);
      }
    }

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
    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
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
    var mutableParentContainers = new List<IRoContainer>(
        parentModels.Select(m => m.MutableContainer));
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

    // Also include substituted generated members if this is a constructed generic
    // whose OriginalDefinition generates disambiguators.
    if (isConstructedGeneric) {
      var origModel = this.Build(typeSymbol.OriginalDefinition);
      var substitutionMap = BuildTypeParameterMap_(
          typeSymbol.OriginalDefinition,
          typeSymbol);

      var substitutedRoGenerated = origModel.ReadOnlyContainer.GeneratedMembers
          .Select(m => SubstituteMember_(m, typeSymbol, substitutionMap))
          .Where(m => !readOnlyGeneratedMembers.Any(existing => existing.Signature.Equals(m.Signature)))
          .ToArray();
      if (substitutedRoGenerated.Length > 0) {
        readOnlyGeneratedMembers.AddRange(substitutedRoGenerated);
      }
    }

    var mutableGeneratedMembers = new List<IRoMember>();
    var explicitImplementations = new List<RoImplementationEntry>();

    if (typeSymbol.HasAttribute<GenerateReadOnlyAttribute>()) {
      var allInheritedAndReadOnlySelf =
          mutableInheritedMembers
              .Concat(readOnlyContainer.GetDeclaredAndGeneratedMembers())
              .GroupBy(m => (m.DeclaringContainer, m.IsReadOnlyInterfaceMember, m.Signature))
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
          var pool = nonReadOnlyCandidates.Length > 0
              ? nonReadOnlyCandidates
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
        explicitImplementations);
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
        new HashSet<(INamedTypeSymbol Symbol, bool IsReadOnly)>(
            new ContainerKeyComparer());
    var stack = new Stack<IRoContainer>(directParents.Reverse());

    while (stack.Count > 0) {
      var current = stack.Pop();
      if (!visitedContainers.Add((current.Symbol, current.IsReadOnlyInterface))) {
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

  private static List<List<IRoMember>> BuildCollisionGroups_(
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
            if (ShouldMergeNarrowingGroup_(currentGroup, groupList[j])) {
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

  private static bool ShouldMergeNarrowingGroup_(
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
    var hasWinner = TryPickSubsumingWinner_(combined, out _);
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

  private static bool TryPickSubsumingWinner_(
      IReadOnlyList<IRoMember> members,
      out IRoMember winner) {
    // Prefer non-ReadOnlyInterfaceMember candidates when types are equally specific.
    var ordered = members
        .OrderBy(m => m.IsReadOnlyInterfaceMember ? 1 : 0)
        .ToArray();

    foreach (var candidate in ordered) {
      if (ordered.All(other => Subsumes_(candidate, other))) {
        winner = candidate;
        return true;
      }
    }

    winner = ordered[0];
    return false;
  }

  private static IRoMember PickMostSpecificMember_(
      IReadOnlyList<IRoMember> members) {
    if (TryPickSubsumingWinner_(members, out var winner)) {
      return winner;
    }

    // Fallback: pick non-readonly candidate with deepest interface/type hierarchy.
    return members
        .OrderBy(m => m.IsReadOnlyInterfaceMember ? 1 : 0)
        .ThenByDescending(m => GetReturnTypeSymbol_(m).AllInterfaces.Length)
        .First();
  }

  private static bool Subsumes_(IRoMember specific, IRoMember general) {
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
    if (!IsRoTypeConvertibleTo_(specificReturn, generalReturn)) {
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

      if (gp.RefKind is not (RefKind.None or RefKind.In)) {
        return false;
      }

      if (!IsRoTypeConvertibleTo_(sp.Type, gp.Type)) {
        return false;
      }
    }

    return true;
  }

  private static RoImplementationEntry CreateImplementationEntry_(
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
      castSetter = !IsRoTypeConvertibleTo_(ifacePropType, targetPropType);
    }

    var ifaceParams = GetParameterInfos_(ifaceMember);
    var targetParams = GetParameterInfos_(targetMember);
    var castParams = ImmutableArray.CreateBuilder<bool>(ifaceParams.Count);
    for (var i = 0; i < ifaceParams.Count; ++i) {
      var ip = ifaceParams[i].Type;
      var tp = targetParams[i].Type;
      castParams.Add(!IsRoTypeConvertibleTo_(ip, tp));
    }

    return new RoImplementationEntry(
        ifaceMember,
        targetMember,
        castReturn,
        castSetter,
        castParams.MoveToImmutable());
  }

  private static bool IsRoTypeConvertibleTo_(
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
        return srcSym.HasAttribute<GenerateReadOnlyAttribute>() ||
               srcSym.HasBuiltInReadOnlyType(out _, out _);
      }

      return false;
    }

    if (source.MakeConst && !target.MakeConst) {
      return false;
    }

    if (IsSymbolAssignableTo_(srcSym, tgtSym)) {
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
          if (!IsRoTypeConvertibleTo_(srcArg, tgtArg)) {
            return false;
          }
        } else if (variance == VarianceKind.In) {
          if (!IsRoTypeConvertibleTo_(tgtArg, srcArg)) {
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
       .Select(m => (m.DeclaringContainer, m.IsReadOnlyInterfaceMember))
       .Distinct(new ContainerKeyComparer())
       .Count();

  private static int GetDistinctLogicalSourceCount_(
      IEnumerable<IRoMember> members)
    => members
       .Select(m => GetLogicalContainerKey_(m))
       .Distinct(new LogicalContainerKeyComparer())
       .Count();

  private static (INamedTypeSymbol Origin, string TypeArgsKey)
      GetLogicalContainerKey_(IRoMember member) {
    var container = member.DeclaringContainer;
    if (!container.IsGenericType) {
      return (container.OriginalDefinition, "");
    }

    // Distinguish ITopType<ITopType> from IReadOnlyTopType<IReadOnlyTopType>
    // while treating IBase and IReadOnlyBase (when non-generic or matching
    // readonly-transformed args) as the same logical parent line.
    var argsKey = string.Join(
        ",",
        container.TypeArguments.Select(arg => {
          var isConst = member.IsReadOnlyInterfaceMember &&
                        arg.HasAttribute<GenerateReadOnlyAttribute>();
          var name = isConst
              ? arg.GetConstInterfaceName()
              : arg.Name;
          return $"{arg.GetFullyQualifiedNamespace()}.{name}";
        }));
    return (container.OriginalDefinition, argsKey);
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
        return new RoIndexer(
            indexer,
            declaringContainer,
            new RoTypeSymbol(indexer.Type, isReadOnlyInterface, indexer),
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
        return new RoProperty(
            property,
            declaringContainer,
            new RoTypeSymbol(property.Type, isReadOnlyInterface, property),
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
        return new RoMethod(
            method,
            declaringContainer,
            new RoTypeSymbol(method.ReturnType, isReadOnlyInterface, method),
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
    if (isReadOnlyInterface &&
        parameter.Type is not ITypeParameterSymbol &&
        originalParameter.Type is ITypeParameterSymbol origTp &&
        SymbolEqualityComparer.Default.Equals(
            origTp.ContainingSymbol,
            declaringContainer.OriginalDefinition) &&
        !origTp.HasAttribute<KeepMutableTypeAttribute>()) {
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

  private static IRoMember SubstituteMember_(
      IRoMember member,
      INamedTypeSymbol declaringContainer,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map) {
    switch (member) {
      case RoIndexer indexer: {
        var subType = SubstituteType_(indexer.Type.TypeSymbol, map);
        var subParams = indexer.Parameters
            .Select(p => SubstituteParameter_(
                        p,
                        indexer.IsReadOnlyInterfaceMember,
                        map))
            .ToArray();
        return new RoIndexer(
            (IPropertySymbol) indexer.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subType,
                indexer.Type.MakeConst,
                indexer.TypeInfo.SymbolForAttributeChecks),
            subParams,
            indexer.HasGetter,
            indexer.HasSetter,
            indexer.IsConstMember,
            indexer.IsReadOnlyInterfaceMember,
            indexer.RequiresNewModifier,
            indexer.ReturnRefKind);
      }
      case RoProperty prop: {
        var subType = SubstituteType_(prop.Type.TypeSymbol, map);
        return new RoProperty(
            (IPropertySymbol) prop.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subType,
                prop.Type.MakeConst,
                prop.TypeInfo.SymbolForAttributeChecks),
            prop.HasGetter,
            prop.HasSetter,
            prop.IsConstMember,
            prop.IsReadOnlyInterfaceMember,
            prop.RequiresNewModifier,
            prop.ReturnRefKind);
      }
      case RoMethod method: {
        var subRet = SubstituteType_(method.ReturnType.TypeSymbol, map);
        var subParams = method.Parameters
            .Select(p => SubstituteParameter_(
                        p,
                        method.IsReadOnlyInterfaceMember,
                        map))
            .ToArray();
        return new RoMethod(
            (IMethodSymbol) method.UnderlyingSymbol,
            declaringContainer,
            new RoTypeSymbol(
                subRet,
                method.ReturnType.MakeConst,
                method.ReturnTypeInfo.SymbolForAttributeChecks),
            subParams,
            method.TypeParameters,
            method.IsConstMember,
            method.IsReadOnlyInterfaceMember,
            method.RequiresNewModifier,
            method.ReturnRefKind);
      }
      default:
        return member;
    }
  }

  private static RoParameterInfo SubstituteParameter_(
      RoParameterInfo parameter,
      bool isReadOnlyInterfaceMember,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map) {
    var origType = parameter.Type.TypeSymbol;
    var subType = SubstituteType_(origType, map);
    var makeConst = parameter.Type.MakeConst;
    if (!makeConst &&
        isReadOnlyInterfaceMember &&
        origType is ITypeParameterSymbol origTp &&
        subType is not ITypeParameterSymbol &&
        !((parameter.Type.SymbolForAttributeChecks ?? origTp)
              .HasAttribute<KeepMutableTypeAttribute>())) {
      makeConst = true;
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

  private static ITypeSymbol SubstituteType_(
      ITypeSymbol type,
      IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map) {
    if (type is ITypeParameterSymbol tp && map.TryGetValue(tp, out var repl)) {
      return tp.NullableAnnotation == NullableAnnotation.Annotated
          ? repl.WithNullableAnnotation(NullableAnnotation.Annotated)
          : repl;
    }

    if (type is INamedTypeSymbol { IsGenericType: true } named &&
        named.TypeArguments.Length > 0) {
      var args = named.TypeArguments.Select(a => SubstituteType_(a, map))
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
             parentSymbol.TypeArguments[0].GetFullyQualifiedNamespace() ==
             symbol.GetFullyQualifiedNamespace() &&
             parentSymbol.TypeArguments[0].Name == symbol.Name);
  }

  public static bool IsTypeAlreadyConst(INamedTypeSymbol typeSymbol) {
    if (typeSymbol.IsType(typeof(IEnumerable<>))) {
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

  private sealed class ContainerKeyComparer
      : IEqualityComparer<(INamedTypeSymbol Symbol, bool IsReadOnly)> {
    public bool Equals(
        (INamedTypeSymbol Symbol, bool IsReadOnly) x,
        (INamedTypeSymbol Symbol, bool IsReadOnly) y)
      => x.IsReadOnly == y.IsReadOnly &&
         SymbolEqualityComparer.Default.Equals(x.Symbol, y.Symbol);

    public int GetHashCode((INamedTypeSymbol Symbol, bool IsReadOnly) obj) {
      unchecked {
        return (SymbolEqualityComparer.Default.GetHashCode(obj.Symbol) * 397) ^
               obj.IsReadOnly.GetHashCode();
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
