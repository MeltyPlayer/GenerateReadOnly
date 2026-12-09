using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using readOnly.types;
using readOnly.util.generators;
using readOnly.util.symbols;
using readOnly.util.syntax;
using readOnly.util.text;


namespace readOnly.generator;

[Generator(LanguageNames.CSharp)]
public class ReadOnlyTypeGenerator
    : BNamedTypesWithAttributeGenerator<GenerateReadOnlyAttribute> {
  internal override bool FilterNamedTypesBeforeGenerating(
      TypeDeclarationSyntax syntax,
      INamedTypeSymbol symbol)
    => syntax.IsPartial() && !symbol.IsStatic && !symbol.IsRefLikeType;

  internal override IEnumerable<(string fileName, string source)>
      GenerateSourcesForNamedType(INamedTypeSymbol symbol,
                                  SemanticModel semanticModel,
                                  TypeDeclarationSyntax syntax) {
    if (symbol.IsInterface() &&
        !ReadOnlyTypeGeneratorUtil.SupportsDefaultInterfaceImplementations(
            semanticModel.Compilation)) {
      yield break;
    }

    yield return ($"{symbol.GetUniqueNameForGenerator()}_readOnly.g.cs",
                  GenerateSourceForNamedType(
                      symbol,
                      semanticModel,
                      syntax));
  }

  public static string GenerateSourceForNamedType(
      INamedTypeSymbol typeSymbol,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    var sb = new StringBuilder();
    using var sw = new SourceWriter(new StringWriter(sb));

    sw.WriteLine("#nullable enable")
      .WriteLine()
      .WriteNamespaceAndParentTypeBlocks(
          typeSymbol,
          () => {
            var builder = new RoContainerBuilder(semanticModel.Compilation);
            var model = builder.Build(typeSymbol);
            var myReadOnlyInterfaceName = typeSymbol.GetConstInterfaceName();

            var roMembers = model.ReadOnlyContainer
                .GetDeclaredAndGeneratedMembers()
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ToArray();

            // Class / Struct / Interface partial declaration
            {
              var blockPrefix =
                  typeSymbol.GetQualifiersAndNameAndGenericParametersFor() +
                  " : " +
                  typeSymbol.GetNameAndGenericParametersFor(
                      myReadOnlyInterfaceName);

              var generatedMembers = model.MutableContainer.GeneratedMembers
                  .OrderBy(m => m.Name, StringComparer.Ordinal)
                  .ToArray();

              var formattedImplementations = model.ExplicitImplementations
                  .Select(entry => (
                              entry,
                              interfacePrefix: FormatDeclaringInterface_(
                                  typeSymbol,
                                  entry.InterfaceMember,
                                  semanticModel,
                                  syntax)))
                  .GroupBy(x => (x.interfacePrefix, x.entry.InterfaceMember.Signature))
                  .Select(g => g.First())
                  .OrderBy(x => x.entry.InterfaceMember.Name,
                           StringComparer.Ordinal)
                  .ThenBy(x => x.interfacePrefix, StringComparer.Ordinal)
                  .ToArray();

              var enumerableBridges = model.EnumerableBridges
                  .Select(b => (
                              bridge: b,
                              sourceName: FormatRoType_(
                                  typeSymbol,
                                  b.SourceElementType,
                                  semanticModel,
                                  syntax),
                              targetName: FormatRoType_(
                                  typeSymbol,
                                  b.TargetElementType,
                                  semanticModel,
                                  syntax)))
                  .OrderBy(x => x.targetName, StringComparer.Ordinal)
                  .ToArray();

              var mutableInterfaceBridges = model.MutableInterfaceBridges
                  .Select(b => (
                              kind: b.Kind,
                              targetName: FormatRoType_(
                                  typeSymbol,
                                  b.TargetElementType,
                                  semanticModel,
                                  syntax),
                              isValueType: b.TargetElementType.TypeSymbol.IsValueType,
                              rootName: FormatRoType_(
                                  typeSymbol,
                                  b.RootElementType,
                                  semanticModel,
                                  syntax)))
                  .OrderBy(x => (int) x.kind)
                  .ThenBy(x => x.targetName, StringComparer.Ordinal)
                  .ToArray();

              var collectionBridges = model.CollectionBridges
                  .OrderBy(b => (int) b.Kind)
                  .ThenBy(b => b.SourceTypeArgs[0].TypeSymbol.Name, StringComparer.Ordinal)
                  .ToArray();

              if (generatedMembers.Length == 0 &&
                  formattedImplementations.Length == 0 &&
                  enumerableBridges.Length == 0 &&
                  mutableInterfaceBridges.Length == 0 &&
                  collectionBridges.Length == 0) {
                sw.Write(blockPrefix).WriteLine(";");
              } else {
                sw.EnterBlock(blockPrefix);

                foreach (var generatedMember in generatedMembers) {
                  WriteSynthesizedDisambiguator_(
                      sw,
                      typeSymbol,
                      generatedMember,
                      semanticModel,
                      syntax);
                }

                foreach (var (entry, interfacePrefix) in
                         formattedImplementations) {
                  WriteExplicitImplementation_(
                      sw,
                      typeSymbol,
                      entry,
                      interfacePrefix,
                      semanticModel,
                      syntax);
                }

                foreach (var (bridge, sourceName, targetName) in
                         enumerableBridges) {
                  WriteEnumerableBridge_(
                      sw,
                      typeSymbol,
                      bridge,
                      sourceName,
                      targetName,
                      semanticModel,
                      syntax);
                }

                foreach (var (kind, targetName, isValueType, rootName) in mutableInterfaceBridges) {
                  WriteComparisonBridge_(sw, kind, targetName, isValueType, rootName);
                }

                foreach (var collectionBridge in collectionBridges) {
                  WriteCollectionBridge_(
                      sw,
                      typeSymbol,
                      collectionBridge,
                      semanticModel,
                      syntax);
                }

                sw.ExitBlock();
              }
            }
            sw.WriteLine("");

            // Interface (IReadOnly*)
            {
              sw.Write(
                  SymbolTypeUtil.AccessibilityToModifier(
                      typeSymbol.DeclaredAccessibility));
              sw.Write(" partial interface ");

              var blockPrefix = myReadOnlyInterfaceName;
              var underlyingConstSymbols =
                  roMembers.Select(m => m.UnderlyingSymbol).ToArray();
              blockPrefix += typeSymbol
                  .GetGenericParametersWithVarianceForReadOnlyVersion(
                      underlyingConstSymbols);

              var isExternallyVisible = typeSymbol.IsExternallyVisible();
              var parentConstNames =
                  RoContainerBuilder.GetDirectBaseTypeAndInterfaces(typeSymbol)
                      .Select(i => builder.ResolveParentForReadOnlyBaseList(
                                  i,
                                  typeSymbol))
                      .Where(i => i != null &&
                                  (i.HasAttribute<GenerateReadOnlyAttribute>() ||
                                   RoContainerBuilder.IsTypeAlreadyConst(i)) &&
                                  (!isExternallyVisible ||
                                   i.IsExternallyVisible()))
                      .Select(i => typeSymbol
                                  .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                                      i!,
                                      semanticModel,
                                      syntax))
                      .ToArray();
              if (parentConstNames.Length > 0) {
                blockPrefix += " : " + string.Join(", ", parentConstNames);
              }

              blockPrefix += typeSymbol.GetTypeConstraintsOrReadonly(
                  typeSymbol.TypeParameters,
                  semanticModel,
                  syntax);

              var readOnlyInterfaceBridges = model.ReadOnlyInterfaceBridges
                  .Select(b => (
                              kind: b.Kind,
                              targetName: FormatRoType_(
                                  typeSymbol,
                                  b.TargetElementType,
                                  semanticModel,
                                  syntax),
                              isValueType: b.TargetElementType.TypeSymbol.IsValueType,
                              rootName: FormatRoType_(
                                  typeSymbol,
                                  b.RootElementType,
                                  semanticModel,
                                  syntax)))
                  .OrderBy(x => (int) x.kind)
                  .ThenBy(x => x.targetName, StringComparer.Ordinal)
                  .ToArray();

              if (roMembers.Length == 0 && readOnlyInterfaceBridges.Length == 0) {
                sw.Write(blockPrefix).WriteLine(";");
              } else {
                sw.EnterBlock(blockPrefix);
                foreach (var roMember in roMembers) {
                  WriteInterfaceMemberDeclaration_(
                      sw,
                      typeSymbol,
                      roMember,
                      semanticModel,
                      syntax);
                }

                foreach (var (kind, targetName, isValueType, rootName) in readOnlyInterfaceBridges) {
                  WriteComparisonBridge_(sw, kind, targetName, isValueType, rootName);
                }

                sw.ExitBlock();
              }
            }
          });

    return sb.ToString();
  }

  private static string FormatDeclaringInterface_(
      INamedTypeSymbol sourceSymbol,
      IRoMember member,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    if (member.IsReadOnlyInterfaceMember &&
        SymbolEqualityComparer.Default.Equals(
            member.DeclaringContainer,
            sourceSymbol)) {
      return sourceSymbol.GetConstInterfaceName() +
             sourceSymbol.GetGenericParameters();
    }

    return member.IsReadOnlyInterfaceMember
        ? sourceSymbol.GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            member.DeclaringContainer,
            semanticModel,
            syntax,
            convertTypeArguments: !member.KeepDeclaringTypeArgsMutable)
        : sourceSymbol.GetQualifiedNameAndGenericsFromCurrentSymbol(
            member.DeclaringContainer,
            semanticModel,
            syntax);
  }

  private static string FormatRoType_(
      INamedTypeSymbol sourceSymbol,
      RoTypeSymbol type,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax)
    => type.MakeConst
        ? sourceSymbol.GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
            type.TypeSymbol,
            semanticModel,
            syntax,
            type.SymbolForAttributeChecks)
        : sourceSymbol.GetQualifiedNameAndGenericsFromCurrentSymbol(
            type.TypeSymbol,
            semanticModel,
            syntax,
            type.SymbolForAttributeChecks);

  private static void WriteSynthesizedDisambiguator_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      IRoMember member,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    var isInterface = typeSymbol.IsInterface();
    if (isInterface) {
      sw.Write("public new ");
    } else {
      sw.Write(SymbolTypeUtil.AccessibilityToModifier(
                   typeSymbol.DeclaredAccessibility))
        .Write(" ");
    }

    switch (member) {
      case RoProperty prop: {
        WriteReturnRefKind_(sw, prop.ReturnRefKind);
        sw.Write(FormatRoType_(typeSymbol, prop.TypeInfo, semanticModel, syntax))
          .Write(" ")
          .Write(prop.Name.EscapeKeyword())
          .WriteLine(prop.HasSetter ? " { get; set; }" : " { get; }");
        break;
      }
      case RoIndexer indexer: {
        WriteReturnRefKind_(sw, indexer.ReturnRefKind);
        sw.Write(FormatRoType_(typeSymbol, indexer.TypeInfo, semanticModel, syntax))
          .Write(" ");
        WriteIndexerSignature_(
            sw,
            typeSymbol,
            indexer.Parameters,
            semanticModel,
            syntax);
        sw.WriteLine(indexer.HasSetter ? " { get; set; }" : " { get; }");
        break;
      }
      case RoMethod method: {
        WriteReturnRefKind_(sw, method.ReturnRefKind);
        sw.Write(FormatRoType_(
                     typeSymbol,
                     method.ReturnTypeInfo,
                     semanticModel,
                     syntax))
          .Write(" ");
        WriteMethodSignature_(
            sw,
            typeSymbol,
            method,
            includeDefaultValues: false,
            semanticModel,
            syntax);
        sw.Write(typeSymbol.GetTypeConstraintsOrReadonly(
                     method.TypeParameters,
                     semanticModel,
                     syntax,
                     convertToReadOnly: false))
          .WriteLine(";");
        break;
      }
    }
  }

  private static void WriteInterfaceMemberDeclaration_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      IRoMember member,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    sw.Write(SymbolTypeUtil.InterfaceMemberAccessibilityModifier(
                 typeSymbol.DeclaredAccessibility))
      .Write(" ");
    if (member.RequiresNewModifier) {
      sw.Write("new ");
    }

    switch (member) {
      case RoProperty prop: {
        WriteReturnRefKind_(sw, prop.ReturnRefKind);
        sw.Write(FormatRoType_(typeSymbol, prop.TypeInfo, semanticModel, syntax))
          .Write(" ")
          .Write(prop.Name.EscapeKeyword())
          .WriteLine(" { get; }");
        break;
      }
      case RoIndexer indexer: {
        WriteReturnRefKind_(sw, indexer.ReturnRefKind);
        sw.Write(FormatRoType_(typeSymbol, indexer.TypeInfo, semanticModel, syntax))
          .Write(" ");
        WriteIndexerSignature_(
            sw,
            typeSymbol,
            indexer.Parameters,
            semanticModel,
            syntax);
        sw.WriteLine(" { get; }");
        break;
      }
      case RoMethod method: {
        WriteReturnRefKind_(sw, method.ReturnRefKind);
        sw.Write(FormatRoType_(
                     typeSymbol,
                     method.ReturnTypeInfo,
                     semanticModel,
                     syntax))
          .Write(" ");
        WriteMethodSignature_(
            sw,
            typeSymbol,
            method,
            includeDefaultValues: true,
            semanticModel,
            syntax);
        sw.Write(typeSymbol.GetTypeConstraintsOrReadonly(
                     method.TypeParameters,
                     semanticModel,
                     syntax,
                     convertToReadOnly: false))
          .WriteLine(";");
        break;
      }
    }
  }

  private static void WriteReturnRefKind_(SourceWriter sw, RefKind refKind) {
    if (refKind == RefKind.RefReadOnly) {
      sw.Write("ref readonly ");
    } else if (refKind == RefKind.Ref) {
      sw.Write("ref ");
    }
  }

  private static void WriteExplicitImplementation_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      RoImplementationEntry entry,
      string interfacePrefix,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    var ifaceMember = entry.InterfaceMember;
    var targetMember = entry.TargetMember;

    switch (ifaceMember) {
      case RoProperty ifaceProp: {
        var targetProp = (RoProperty) targetMember;
        WriteReturnRefKind_(sw, ifaceProp.ReturnRefKind);
        sw.Write(FormatRoType_(
                     typeSymbol,
                     ifaceProp.TypeInfo,
                     semanticModel,
                     syntax))
          .Write(" ")
          .Write(interfacePrefix)
          .Write(".")
          .Write(ifaceProp.Name.EscapeKeyword());

        var targetName = targetProp.Name.EscapeKeyword();
        var getterExpr = ifaceProp.IsReadOnlyInterfaceMember
            ? ConvertExpression_(
                typeSymbol,
                ifaceProp.TypeInfo,
                targetName,
                semanticModel,
                syntax,
                ifaceProp.ReturnRefKind)
            : (ifaceProp.ReturnRefKind != RefKind.None
                ? $"ref {targetName}"
                : targetName);

        if (!ifaceProp.HasSetter) {
          sw.Write(" => ")
            .Write(getterExpr)
            .WriteLine(";");
        } else {
          sw.EnterBlock(" ");
          if (ifaceProp.HasGetter) {
            sw.Write("get => ")
              .Write(getterExpr)
              .WriteLine(";");
          }

          var setterCast = entry.CastSetterValueToTargetType
              ? $"({FormatRoType_(typeSymbol, targetProp.TypeInfo, semanticModel, syntax)}) "
              : "";
          sw.Write("set => ")
            .Write(targetName)
            .Write(" = ")
            .Write(setterCast)
            .WriteLine("value;");
          sw.ExitBlock();
        }
        break;
      }
      case RoIndexer ifaceIndexer: {
        var targetIndexer = (RoIndexer) targetMember;
        WriteReturnRefKind_(sw, ifaceIndexer.ReturnRefKind);
        sw.Write(FormatRoType_(
                     typeSymbol,
                     ifaceIndexer.TypeInfo,
                     semanticModel,
                     syntax))
          .Write(" ")
          .Write(interfacePrefix)
          .Write(".");
        WriteIndexerSignature_(
            sw,
            typeSymbol,
            ifaceIndexer.Parameters,
            semanticModel,
            syntax);

        var isDictionaryReadOnlyIndexerWithCastKey =
            !ifaceIndexer.HasSetter &&
            ifaceIndexer.IsReadOnlyInterfaceMember &&
            ifaceIndexer.UnderlyingSymbol.OriginalDefinition.ContainingType
                .IsType(typeof(IReadOnlyDictionary<,>)) &&
            ifaceIndexer.Parameters.Count == 1 &&
            entry.CastParametersToTargetType.Length == 1 &&
            entry.CastParametersToTargetType[0];

        string getterExpr;
        string indexerAccess;
        if (isDictionaryReadOnlyIndexerWithCastKey) {
          var keyParamName = ifaceIndexer.Parameters[0].Name.EscapeKeyword();
          var targetKeyType = FormatRoType_(
              typeSymbol,
              targetIndexer.Parameters[0].Type,
              semanticModel,
              syntax);
          indexerAccess = $"this[{keyParamName}]";
          var valueExpr = ConvertExpression_(
              typeSymbol,
              ifaceIndexer.TypeInfo,
              "this[__ro_k]",
              semanticModel,
              syntax,
              ifaceIndexer.ReturnRefKind);
          getterExpr =
              $"{keyParamName} is {targetKeyType} __ro_k ? {valueExpr} : throw new global::System.Collections.Generic.KeyNotFoundException()";
        } else {
          var argList = BuildArgumentListString_(
              typeSymbol,
              ifaceIndexer.Parameters,
              targetIndexer.Parameters,
              entry.CastParametersToTargetType,
              semanticModel,
              syntax);
          indexerAccess = $"this[{argList}]";
          getterExpr = ifaceIndexer.IsReadOnlyInterfaceMember
              ? ConvertExpression_(
                  typeSymbol,
                  ifaceIndexer.TypeInfo,
                  indexerAccess,
                  semanticModel,
                  syntax,
                  ifaceIndexer.ReturnRefKind)
              : (ifaceIndexer.ReturnRefKind != RefKind.None
                  ? $"ref {indexerAccess}"
                  : indexerAccess);
        }

        if (!ifaceIndexer.HasSetter) {
          sw.Write(" => ")
            .Write(getterExpr)
            .WriteLine(";");
        } else {
          sw.EnterBlock(" ");
          if (ifaceIndexer.HasGetter) {
            sw.Write("get => ")
              .Write(getterExpr)
              .WriteLine(";");
          }

          var setterCast = entry.CastSetterValueToTargetType
              ? $"({FormatRoType_(typeSymbol, targetIndexer.TypeInfo, semanticModel, syntax)}) "
              : "";
          sw.Write("set => ")
            .Write(indexerAccess)
            .Write(" = ")
            .Write(setterCast)
            .WriteLine("value;");
          sw.ExitBlock();
        }
        break;
      }
      case RoMethod ifaceMethod: {
        var targetMethod = (RoMethod) targetMember;
        var accessName = ifaceMethod.Name.EscapeKeyword();
        WriteReturnRefKind_(sw, ifaceMethod.ReturnRefKind);
        sw.Write(FormatRoType_(
                     typeSymbol,
                     ifaceMethod.ReturnTypeInfo,
                     semanticModel,
                     syntax))
          .Write(" ")
          .Write(interfacePrefix)
          .Write(".");
        WriteMethodSignature_(
            sw,
            typeSymbol,
            ifaceMethod,
            includeDefaultValues: false,
            semanticModel,
            syntax);

        var outTemps = new List<(int Index, string ParamName, string TempName, RoTypeSymbol IfaceParamType, RoTypeSymbol TargetParamType)>();
        var argList = BuildArgumentListString_(
            typeSymbol,
            ifaceMethod.Parameters,
            targetMethod.Parameters,
            entry.CastParametersToTargetType,
            semanticModel,
            syntax,
            outTemps);
        var callExpr =
            $"{accessName}{ifaceMethod.TypeParameters.GetGenericParameters()}({argList})";
        var returnExpr = ifaceMethod.IsReadOnlyInterfaceMember
            ? ConvertExpression_(
                typeSymbol,
                ifaceMethod.ReturnTypeInfo,
                callExpr,
                semanticModel,
                syntax,
                ifaceMethod.ReturnRefKind)
            : (ifaceMethod.ReturnRefKind != RefKind.None
                ? $"ref {callExpr}"
                : callExpr);

        if (outTemps.Count == 0) {
          sw.Write(" => ")
            .Write(returnExpr)
            .WriteLine(";");
        } else {
          var isVoid = ifaceMethod.ReturnTypeInfo.TypeSymbol.IsType(typeof(void));
          var isByRef = ifaceMethod.ReturnRefKind != RefKind.None;
          sw.EnterBlock(" ");
          if (isVoid) {
            sw.Write(callExpr).WriteLine(";");
          } else if (isByRef) {
            var refVarModifier = ifaceMethod.ReturnRefKind == RefKind.Ref
                ? "ref var __ro_ret = "
                : "ref readonly var __ro_ret = ";
            sw.Write(refVarModifier).Write(returnExpr).WriteLine(";");
          } else {
            sw.Write("var __ro_ret = ").Write(returnExpr).WriteLine(";");
          }

          foreach (var (_, paramName, tempName, ifaceParamType, _) in outTemps) {
            var outAssignExpr = ifaceParamType.MakeConst
                ? ConvertExpression_(
                    typeSymbol,
                    ifaceParamType,
                    tempName,
                    semanticModel,
                    syntax)
                : tempName;
            sw.Write(paramName).Write(" = ").Write(outAssignExpr).WriteLine(";");
          }

          if (!isVoid) {
            sw.WriteLine(isByRef ? "return ref __ro_ret;" : "return __ro_ret;");
          }

          sw.ExitBlock();
        }
        break;
      }
    }
  }

  private static void WriteEnumerableBridge_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      RoEnumerableBridge bridge,
      string sourceName,
      string targetName,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    var sourceEnumerable =
        $"((System.Collections.Generic.IEnumerable<{sourceName}>) this)";
    string body;
    if (bridge.IsCovariantlyConvertible &&
        ReadOnlyConversionBuilder.BuildConversion(
            typeSymbol,
            bridge.TargetElementType.SymbolForAttributeChecks,
            bridge.SourceElementType.TypeSymbol,
            "__ro_x0",
            semanticModel,
            syntax) is { HasError: false, Expression: "__ro_x0" }) {
      body = $"{sourceEnumerable}.GetEnumerator()";
    } else {
      var itemConversion = ConvertExpression_(
          typeSymbol,
          new RoTypeSymbol(
              bridge.SourceElementType.TypeSymbol,
              makeConst: true,
              bridge.TargetElementType.SymbolForAttributeChecks),
          "__ro_x0",
          semanticModel,
          syntax);
      body =
          $"global::readOnly.runtime.ReadOnlyAdapters.WrapEnumerable<{sourceName}, {targetName}>({sourceEnumerable}, __ro_x0 => {itemConversion}).GetEnumerator()";
    }

    sw.Write("System.Collections.Generic.IEnumerator<")
      .Write(targetName)
      .Write("> System.Collections.Generic.IEnumerable<")
      .Write(targetName)
      .Write(">.GetEnumerator() => ")
      .Write(body)
      .WriteLine(";");
  }

  private static void WriteComparisonBridge_(
      SourceWriter sw,
      RoComparisonInterfaceKind kind,
      string targetName,
      bool isValueType,
      string rootName) {
    var paramType = isValueType ? targetName : $"{targetName}?";
    switch (kind) {
      case RoComparisonInterfaceKind.EQUATABLE:
        sw.Write("bool System.IEquatable<")
          .Write(targetName)
          .Write(">.Equals(")
          .Write(paramType)
          .Write(" other) => ((System.IEquatable<")
          .Write(rootName)
          .WriteLine(">) this).Equals(other);");
        break;
      case RoComparisonInterfaceKind.COMPARABLE:
        sw.Write("int System.IComparable<")
          .Write(targetName)
          .Write(">.CompareTo(")
          .Write(paramType)
          .Write(" other) => ((System.IComparable<")
          .Write(rootName)
          .WriteLine(">) this).CompareTo(other);");
        break;
      case RoComparisonInterfaceKind.COMPARER:
        sw.Write("int System.Collections.Generic.IComparer<")
          .Write(targetName)
          .Write(">.Compare(")
          .Write(paramType)
          .Write(" x, ")
          .Write(paramType)
          .Write(" y) => ((System.Collections.Generic.IComparer<")
          .Write(rootName)
          .WriteLine(">) this).Compare(x, y);");
        break;
      case RoComparisonInterfaceKind.EQUALITY_COMPARER:
        sw.Write("bool System.Collections.Generic.IEqualityComparer<")
          .Write(targetName)
          .Write(">.Equals(")
          .Write(paramType)
          .Write(" x, ")
          .Write(paramType)
          .Write(" y) => ((System.Collections.Generic.IEqualityComparer<")
          .Write(rootName)
          .WriteLine(">) this).Equals(x, y);");
        sw.Write("int System.Collections.Generic.IEqualityComparer<")
          .Write(targetName)
          .Write(">.GetHashCode(")
          .Write(targetName)
          .Write(" obj) => ((System.Collections.Generic.IEqualityComparer<")
          .Write(rootName)
          .WriteLine(">) this).GetHashCode(obj);");
        break;
    }
  }

  private static void WriteCollectionBridge_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      RoCollectionBridge bridge,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    switch (bridge.Kind) {
      case RoCollectionBridgeKind.ASYNC_ENUMERABLE: {
        var srcType = bridge.SourceTypeArgs[0];
        var tgtType = bridge.TargetTypeArgs[0];
        var srcName = FormatRoType_(typeSymbol, srcType, semanticModel, syntax);
        var tgtName = FormatRoType_(typeSymbol, tgtType, semanticModel, syntax);
        string body;
        if (srcType.TypeSymbol.IsReferenceType &&
            ReadOnlyConversionBuilder.BuildConversion(
                typeSymbol,
                tgtType.SymbolForAttributeChecks,
                srcType.TypeSymbol,
                "__ro_x0",
                semanticModel,
                syntax) is { HasError: false, Expression: "__ro_x0" }) {
          body = $"((System.Collections.Generic.IAsyncEnumerable<{srcName}>) this).GetAsyncEnumerator(cancellationToken)";
        } else if (!ReadOnlyTypeGeneratorUtil.SupportsAsyncEnumerableAdapter(
                       semanticModel.Compilation)) {
          // Diagnostic GRO005 is reported by analyzer when WrapAsyncEnumerable is unavailable.
          body = "throw new global::System.NotSupportedException()";
        } else {
          var itemConversion = ConvertExpression_(
              typeSymbol,
              new RoTypeSymbol(
                  srcType.TypeSymbol,
                  makeConst: true,
                  tgtType.SymbolForAttributeChecks),
              "__ro_x0",
              semanticModel,
              syntax);
          body =
              $"global::readOnly.runtime.ReadOnlyAdapters.WrapAsyncEnumerable<{srcName}, {tgtName}>((System.Collections.Generic.IAsyncEnumerable<{srcName}>) this, __ro_x0 => {itemConversion}).GetAsyncEnumerator(cancellationToken)";
        }

        sw.Write("System.Collections.Generic.IAsyncEnumerator<")
          .Write(tgtName)
          .Write("> System.Collections.Generic.IAsyncEnumerable<")
          .Write(tgtName)
          .Write(">.GetAsyncEnumerator(System.Threading.CancellationToken cancellationToken) => ")
          .Write(body)
          .WriteLine(";");
        break;
      }
      case RoCollectionBridgeKind.READ_ONLY_COLLECTION: {
        var srcType = bridge.SourceTypeArgs[0];
        var tgtType = bridge.TargetTypeArgs[0];
        var srcName = FormatRoType_(typeSymbol, srcType, semanticModel, syntax);
        var tgtName = FormatRoType_(typeSymbol, tgtType, semanticModel, syntax);
        sw.Write("int System.Collections.Generic.IReadOnlyCollection<")
          .Write(tgtName)
          .Write(">.Count => ((System.Collections.Generic.IReadOnlyCollection<")
          .Write(srcName)
          .WriteLine(">) this).Count;");
        break;
      }
      case RoCollectionBridgeKind.READ_ONLY_SET: {
        var srcType = bridge.SourceTypeArgs[0];
        var tgtType = bridge.TargetTypeArgs[0];
        var srcName = FormatRoType_(typeSymbol, srcType, semanticModel, syntax);
        var tgtName = FormatRoType_(typeSymbol, tgtType, semanticModel, syntax);
        var supportsReadOnlySetAdapter =
            ReadOnlyTypeGeneratorUtil.SupportsReadOnlySetAdapter(
                semanticModel.Compilation);
        var itemConversion = ConvertExpression_(
            typeSymbol,
            new RoTypeSymbol(
                srcType.TypeSymbol,
                makeConst: true,
                tgtType.SymbolForAttributeChecks),
            "__ro_x0",
            semanticModel,
            syntax);
        var wrapped = supportsReadOnlySetAdapter
            ? $"global::readOnly.runtime.ReadOnlyAdapters.WrapReadOnlySet<{srcName}, {tgtName}>((System.Collections.Generic.IReadOnlySet<{srcName}>) this, __ro_x0 => {itemConversion})"
            : null;

        var srcUnwrapped = srcType.TypeSymbol
            .UnwrapNullable()
            .WithNullableAnnotation(NullableAnnotation.None);
        var srcPatternName = FormatRoType_(
            typeSymbol,
            new RoTypeSymbol(
                srcUnwrapped,
                makeConst: false,
                srcType.SymbolForAttributeChecks),
            semanticModel,
            syntax);
        var allowsNull =
            !srcType.TypeSymbol.IsValueType ||
            srcType.TypeSymbol.IsType(typeof(Nullable<>));

        sw.Write("bool System.Collections.Generic.IReadOnlySet<")
          .Write(tgtName)
          .Write(">.Contains(")
          .Write(tgtName)
          .Write(" item) => ");
        if (allowsNull) {
          sw.Write("(item is ")
            .Write(srcPatternName)
            .Write(" __ro_s && ((System.Collections.Generic.IReadOnlySet<")
            .Write(srcName)
            .Write(">) this).Contains(__ro_s)) || (item is null && ((System.Collections.Generic.IReadOnlySet<")
            .Write(srcName)
            .WriteLine(">) this).Contains(default!));");
        } else if (srcType.TypeSymbol.TypeKind == TypeKind.TypeParameter) {
          sw.Write("(item is ")
            .Write(srcPatternName)
            .Write(" __ro_s && ((System.Collections.Generic.IReadOnlySet<")
            .Write(srcName)
            .Write(">) this).Contains(__ro_s)) || (item is null && default(")
            .Write(srcPatternName)
            .Write(") is null && ((System.Collections.Generic.IReadOnlySet<")
            .Write(srcName)
            .WriteLine(">) this).Contains(default!));");
        } else {
          sw.Write("item is ")
            .Write(srcPatternName)
            .Write(" __ro_s && ((System.Collections.Generic.IReadOnlySet<")
            .Write(srcName)
            .WriteLine(">) this).Contains(__ro_s);");
        }

        foreach (var setMethod in new[] {
                     "IsProperSubsetOf",
                     "IsProperSupersetOf",
                     "IsSubsetOf",
                     "IsSupersetOf",
                     "Overlaps",
                     "SetEquals",
                 }) {
          sw.Write("bool System.Collections.Generic.IReadOnlySet<")
            .Write(tgtName)
            .Write(">.")
            .Write(setMethod)
            .Write("(System.Collections.Generic.IEnumerable<")
            .Write(tgtName)
            .Write("> other) => ")
            .Write(wrapped != null
                       ? $"{wrapped}.{setMethod}(other)"
                       : "throw new global::System.NotSupportedException()")
            .WriteLine(";");
        }
        break;
      }
      case RoCollectionBridgeKind.READ_ONLY_DICTIONARY: {
        var srcKeyType = bridge.SourceTypeArgs[0];
        var srcValType = bridge.SourceTypeArgs[1];
        var tgtKeyType = bridge.TargetTypeArgs[0];
        var tgtValType = bridge.TargetTypeArgs[1];
        var srcKeyName = FormatRoType_(typeSymbol, srcKeyType, semanticModel, syntax);
        var srcValName = FormatRoType_(typeSymbol, srcValType, semanticModel, syntax);
        var tgtKeyName = FormatRoType_(typeSymbol, tgtKeyType, semanticModel, syntax);
        var tgtValName = FormatRoType_(typeSymbol, tgtValType, semanticModel, syntax);
        var keyChanged = !string.Equals(srcKeyName, tgtKeyName, StringComparison.Ordinal);
        var valExpr = ConvertExpression_(
            typeSymbol,
            new RoTypeSymbol(
                srcValType.TypeSymbol,
                tgtValType.MakeConst,
                tgtValType.SymbolForAttributeChecks),
            "__ro_raw",
            semanticModel,
            syntax);
        var maybeNullAttr =
            semanticModel.Compilation.GetTypeByMetadataName(
                "System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute") != null
                ? "[System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] "
                : "";

        if (!keyChanged) {
          sw.Write("bool System.Collections.Generic.IReadOnlyDictionary<")
            .Write(tgtKeyName).Write(", ").Write(tgtValName)
            .Write(">.ContainsKey(").Write(tgtKeyName)
            .Write(" key) => ((System.Collections.Generic.IReadOnlyDictionary<")
            .Write(srcKeyName).Write(", ").Write(srcValName)
            .WriteLine(">) this).ContainsKey(key);");

          sw.EnterBlock(
              $"bool System.Collections.Generic.IReadOnlyDictionary<{tgtKeyName}, {tgtValName}>.TryGetValue({tgtKeyName} key, {maybeNullAttr}out {tgtValName} value)");
          sw.WriteLine(
              $"if (((System.Collections.Generic.IReadOnlyDictionary<{srcKeyName}, {srcValName}>) this).TryGetValue(key, out var __ro_raw)) {{");
          sw.WriteLine($"  value = {valExpr};");
          sw.WriteLine("  return true;");
          sw.WriteLine("}");
          sw.WriteLine("value = default!;");
          sw.WriteLine("return false;");
          sw.ExitBlock();
        } else {
          sw.Write("bool System.Collections.Generic.IReadOnlyDictionary<")
            .Write(tgtKeyName).Write(", ").Write(tgtValName)
            .Write(">.ContainsKey(").Write(tgtKeyName)
            .Write(" key) => key is ").Write(srcKeyName)
            .Write(" __ro_k && ((System.Collections.Generic.IReadOnlyDictionary<")
            .Write(srcKeyName).Write(", ").Write(srcValName)
            .WriteLine(">) this).ContainsKey(__ro_k);");

          sw.EnterBlock(
              $"bool System.Collections.Generic.IReadOnlyDictionary<{tgtKeyName}, {tgtValName}>.TryGetValue({tgtKeyName} key, {maybeNullAttr}out {tgtValName} value)");
          sw.WriteLine(
              $"if (key is {srcKeyName} __ro_k && ((System.Collections.Generic.IReadOnlyDictionary<{srcKeyName}, {srcValName}>) this).TryGetValue(__ro_k, out var __ro_raw)) {{");
          sw.WriteLine($"  value = {valExpr};");
          sw.WriteLine("  return true;");
          sw.WriteLine("}");
          sw.WriteLine("value = default!;");
          sw.WriteLine("return false;");
          sw.ExitBlock();
        }
        break;
      }
    }
  }

  private static string ConvertExpression_(
      INamedTypeSymbol typeSymbol,
      RoTypeSymbol typeInfo,
      string expression,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      RefKind returnRefKind = RefKind.None) {
    if (!typeInfo.MakeConst) {
      return returnRefKind != RefKind.None ? $"ref {expression}" : expression;
    }

    var result = ReadOnlyConversionBuilder.BuildConversion(
        typeSymbol,
        typeInfo.SymbolForAttributeChecks,
        typeInfo.TypeSymbol,
        expression,
        semanticModel,
        syntax,
        returnRefKind);
    if (!result.HasError) {
      return result.Expression;
    }

    // Fallback when conversion is invalid (diagnostic GRO005 is reported by analyzer).
    var targetType = FormatRoType_(typeSymbol, typeInfo, semanticModel, syntax);
    return $"({targetType})(object) {expression}";
  }

  private static string BuildArgumentListString_(
      INamedTypeSymbol typeSymbol,
      IReadOnlyList<RoParameterInfo> ifaceParams,
      IReadOnlyList<RoParameterInfo> targetParams,
      IReadOnlyList<bool> castParams,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax,
      List<(int Index, string ParamName, string TempName, RoTypeSymbol IfaceParamType, RoTypeSymbol TargetParamType)>? outTemps = null) {
    var sb = new StringBuilder();
    for (var i = 0; i < ifaceParams.Count; ++i) {
      if (i > 0) {
        sb.Append(", ");
      }

      var param = ifaceParams[i];
      var needCast = i < castParams.Count && castParams[i];
      if (needCast && param.RefKind == RefKind.Out && outTemps != null) {
        var tempName = $"__ro_p{i}";
        var targetTypeText = FormatRoType_(
            typeSymbol,
            targetParams[i].Type,
            semanticModel,
            syntax);
        sb.Append($"out {targetTypeText} {tempName}");
        outTemps.Add((
            i,
            param.Name.EscapeKeyword(),
            tempName,
            param.Type,
            targetParams[i].Type));
        continue;
      }

      if (needCast) {
        var targetTypeText = FormatRoType_(
            typeSymbol,
            targetParams[i].Type,
            semanticModel,
            syntax);
        sb.Append($"({targetTypeText}) ");
      } else {
        var refKindString = param.RefKind.GetRefKindString();
        if (refKindString.Length > 0) {
          sb.Append(refKindString).Append(' ');
        }
      }

      sb.Append(param.Name.EscapeKeyword());
    }
    return sb.ToString();
  }

  private static void WriteIndexerSignature_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      IReadOnlyList<RoParameterInfo> parameters,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    sw.Write("this[");
    for (var i = 0; i < parameters.Count; ++i) {
      if (i > 0) {
        sw.Write(", ");
      }

      var parameter = parameters[i];
      if (parameter.IsParams) {
        sw.Write("params ");
      }

      sw.Write(FormatRoType_(
                   typeSymbol,
                   parameter.Type,
                   semanticModel,
                   syntax))
        .Write(" ")
        .Write(parameter.Name.EscapeKeyword());
    }

    sw.Write("]");
  }

  private static void WriteMethodSignature_(
      SourceWriter sw,
      INamedTypeSymbol typeSymbol,
      RoMethod method,
      bool includeDefaultValues,
      SemanticModel semanticModel,
      TypeDeclarationSyntax syntax) {
    sw.Write(method.Name.EscapeKeyword())
      .Write(method.TypeParameters.GetGenericParameters())
      .Write("(");

    for (var i = 0; i < method.Parameters.Count; ++i) {
      if (i > 0) {
        sw.Write(", ");
      }

      var parameter = method.Parameters[i];
      if (parameter.IsParams) {
        sw.Write("params ");
      }

      var refKindString = parameter.RefKind.GetRefKindString();
      if (refKindString.Length > 0) {
        sw.Write(refKindString).Write(" ");
      }

      sw.Write(FormatRoType_(
                   typeSymbol,
                   parameter.Type,
                   semanticModel,
                   syntax))
        .Write(" ")
        .Write(parameter.Name.EscapeKeyword());

      if (includeDefaultValues && parameter.HasExplicitDefaultValue) {
        sw.Write(" = ")
          .Write(FormatDefaultValue_(
                     typeSymbol,
                     parameter.Type.TypeSymbol,
                     parameter.ExplicitDefaultValue));
      }
    }

    sw.Write(")");
  }

  private static string FormatDefaultValue_(
      INamedTypeSymbol sourceSymbol,
      ITypeSymbol parameterType,
      object? explicitDefaultValue) {
    var defaultValueType = parameterType.UnwrapNullable();
    if (defaultValueType.IsEnum() && explicitDefaultValue != null) {
      var enumTypeName =
          sourceSymbol.GetQualifiedNameFromCurrentSymbol(defaultValueType);
      var numericText =
          Convert.ToString(explicitDefaultValue, CultureInfo.InvariantCulture);
      return $"({enumTypeName}) {numericText}";
    }

    if (explicitDefaultValue == null) {
      return parameterType.IsReferenceType ||
             parameterType.IsType(typeof(Nullable<>))
          ? "null"
          : "default";
    }

    return explicitDefaultValue switch {
        bool b => b ? "true" : "false",
        char c => $"'{EscapeChar_(c, forCharLiteral: true)}'",
        string s => $"\"{EscapeString_(s)}\"",
        float f => float.IsNaN(f) ? "float.NaN" :
            float.IsPositiveInfinity(f) ? "float.PositiveInfinity" :
            float.IsNegativeInfinity(f) ? "float.NegativeInfinity" :
            $"{f.ToString("R", CultureInfo.InvariantCulture)}f",
        double d => double.IsNaN(d) ? "double.NaN" :
            double.IsPositiveInfinity(d) ? "double.PositiveInfinity" :
            double.IsNegativeInfinity(d) ? "double.NegativeInfinity" :
            $"{d.ToString("R", CultureInfo.InvariantCulture)}d",
        decimal m => $"{m.ToString(CultureInfo.InvariantCulture)}m",
        long l => $"{l.ToString(CultureInfo.InvariantCulture)}L",
        ulong ul => $"{ul.ToString(CultureInfo.InvariantCulture)}UL",
        uint ui => $"{ui.ToString(CultureInfo.InvariantCulture)}U",
        _ => Convert.ToString(explicitDefaultValue,
                              CultureInfo.InvariantCulture) ?? "",
    };
  }

  private static string EscapeString_(string value) {
    var sb = new StringBuilder(value.Length);
    foreach (var c in value) {
      sb.Append(EscapeChar_(c, forCharLiteral: false));
    }
    return sb.ToString();
  }

  private static string EscapeChar_(char c, bool forCharLiteral)
    => c switch {
        '\\' => "\\\\",
        '\'' when forCharLiteral => "\\'",
        '"' when !forCharLiteral => "\\\"",
        '\0' => "\\0",
        '\a' => "\\a",
        '\b' => "\\b",
        '\f' => "\\f",
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        '\v' => "\\v",
        _ when char.IsControl(c) => $"\\u{(int) c:X4}",
        _ => c.ToString(),
    };
}
