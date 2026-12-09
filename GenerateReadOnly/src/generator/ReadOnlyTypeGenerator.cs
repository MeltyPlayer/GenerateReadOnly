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

              if (generatedMembers.Length == 0 &&
                  formattedImplementations.Length == 0 &&
                  enumerableBridges.Length == 0) {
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

              if (roMembers.Length == 0) {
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

        var argList = BuildArgumentListString_(
            typeSymbol,
            ifaceIndexer.Parameters,
            targetIndexer.Parameters,
            entry.CastParametersToTargetType,
            semanticModel,
            syntax);
        var indexerAccess = $"this[{argList}]";
        var getterExpr = ifaceIndexer.IsReadOnlyInterfaceMember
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
          sw.EnterBlock(" ");
          if (isVoid) {
            sw.Write(callExpr).WriteLine(";");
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
            sw.WriteLine("return __ro_ret;");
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
