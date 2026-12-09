using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using readOnly.generator;
using readOnly.types;
using readOnly.util.symbols;
using readOnly.util.syntax;

namespace readOnly.analyzer;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class GenerateReadOnlyAnalyzer : DiagnosticAnalyzer {
  public override ImmutableArray<DiagnosticDescriptor>
      SupportedDiagnostics { get; } =
    ImmutableArray.Create(
        Rules.TypeMustBePartial,
        Rules.ParentTypeMustBePartial,
        Rules.Exception,
        Rules.UnsupportedTargetType,
        Rules.UnsafeReadOnlyCast,
        Rules.ReadOnlyInterfaceNameCollision,
        Rules.InvalidConstAttributeUsage
    );

  public override void Initialize(AnalysisContext context) {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();

    context.RegisterSyntaxNodeAction(
        syntaxNodeContext => {
          if (syntaxNodeContext.Node is not TypeDeclarationSyntax syntax) {
            return;
          }

          var symbol =
              syntaxNodeContext.SemanticModel.GetDeclaredSymbol(
                  syntax,
                  syntaxNodeContext.CancellationToken);
          if (symbol is not INamedTypeSymbol namedTypeSymbol) {
            return;
          }

          CheckType(syntaxNodeContext, syntax, namedTypeSymbol);
        },
        SyntaxKind.ClassDeclaration,
        SyntaxKind.StructDeclaration,
        SyntaxKind.InterfaceDeclaration,
        SyntaxKind.RecordDeclaration,
        SyntaxKind.RecordStructDeclaration);

    context.RegisterSyntaxNodeAction(
        syntaxNodeContext => {
          if (syntaxNodeContext.Node is not MethodDeclarationSyntax syntax) {
            return;
          }

          var symbol =
              syntaxNodeContext.SemanticModel.GetDeclaredSymbol(
                  syntax,
                  syntaxNodeContext.CancellationToken);
          if (symbol is not IMethodSymbol methodSymbol) {
            return;
          }

          CheckConstMethod(syntaxNodeContext, methodSymbol);
        },
        SyntaxKind.MethodDeclaration);
  }

  public static void CheckType(
      SyntaxNodeAnalysisContext context,
      TypeDeclarationSyntax syntax,
      INamedTypeSymbol symbol) {
    try {
      if (!symbol.HasAttribute<GenerateReadOnlyAttribute>()) {
        return;
      }

      if (symbol.IsStatic || symbol.IsRefLikeType) {
        if (IsCanonicalDeclaration_(symbol, syntax, context.CancellationToken)) {
          Rules.ReportDiagnostic(
              context,
              symbol,
              Rules.UnsupportedTargetType,
              symbol.Name,
              "static types and ref structs are not supported.");
        }
        return;
      }

      if (symbol.IsInterface() &&
          !ReadOnlyTypeGeneratorUtil.SupportsDefaultInterfaceImplementations(
              context.SemanticModel.Compilation)) {
        if (IsCanonicalDeclaration_(symbol, syntax, context.CancellationToken)) {
          Rules.ReportDiagnostic(
              context,
              symbol,
              Rules.UnsupportedTargetType,
              symbol.Name,
              "interfaces require runtime support for default interface implementations.");
        }
        return;
      }

      if (!syntax.IsPartial()) {
        Rules.ReportDiagnostic(
            context,
            symbol,
            Rules.TypeMustBePartial);
        return;
      }

      if (!IsCanonicalDeclaration_(symbol, syntax, context.CancellationToken)) {
        return;
      }

      var containingType = symbol.ContainingType;
      while (containingType != null) {
        var allPartial = containingType.DeclaringSyntaxReferences.All(
            r => (r.GetSyntax(context.CancellationToken) as
                     TypeDeclarationSyntax)?.IsPartial() ??
                 true);

        if (!allPartial) {
          Rules.ReportDiagnostic(
              context,
              symbol,
              Rules.ParentTypeMustBePartial);
        }

        containingType = containingType.ContainingType;
      }

      CheckReadOnlyInterfaceNameCollision_(context, symbol);

      foreach (var typeParameter in symbol.TypeParameters) {
        foreach (var constraintType in typeParameter.ConstraintTypes) {
          if (constraintType is IErrorTypeSymbol) {
            continue;
          }

          var constraintConversion = ReadOnlyConversionBuilder.BuildConversion(
              symbol,
              typeParameter,
              constraintType,
              "_",
              context.SemanticModel,
              syntax);
          if (constraintConversion.HasError) {
            Rules.ReportDiagnostic(
                context,
                typeParameter,
                Rules.UnsafeReadOnlyCast,
                typeParameter.Name,
                constraintConversion.SourceTypeName ??
                constraintType.ToDisplayString(),
                constraintConversion.TargetTypeName ??
                constraintType.ToDisplayString());
          }
        }
      }

      foreach (var member in RoContainerBuilder
                                 .GetDeclaredInstanceMembers(symbol)
                                 .WhereApplicableForConst(symbol)) {
        var (returnType, returnRefKind) = member switch {
            IMethodSymbol methodSymbol => (
                methodSymbol.ReturnType,
                methodSymbol.ReturnsByRef || methodSymbol.ReturnsByRefReadonly
                    ? RefKind.RefReadOnly
                    : RefKind.None),
            IPropertySymbol propertySymbol => (
                propertySymbol.Type,
                propertySymbol.ReturnsByRef || propertySymbol.ReturnsByRefReadonly
                    ? RefKind.RefReadOnly
                    : RefKind.None),
            _ => (null, RefKind.None),
        };
        if (returnType == null) {
          continue;
        }

        var conversion = ReadOnlyConversionBuilder.BuildConversion(
            symbol,
            member,
            returnType,
            "_",
            context.SemanticModel,
            syntax,
            returnRefKind);
        if (conversion.HasError) {
          var reportTarget =
              SymbolEqualityComparer.Default.Equals(member.ContainingType, symbol) &&
              member.Locations.Any(l => l.IsInSource)
                  ? member
                  : (ISymbol) symbol;
          Rules.ReportDiagnostic(
              context,
              reportTarget,
              Rules.UnsafeReadOnlyCast,
              member.Name,
              conversion.SourceTypeName ?? returnType.ToDisplayString(),
              conversion.TargetTypeName ?? returnType.ToDisplayString());
        }

        if (member is IMethodSymbol constMethod) {
          foreach (var param in constMethod.Parameters) {
            if (param.RefKind != RefKind.Out ||
                param.Type is ITypeParameterSymbol) {
              continue;
            }

            var paramConversion = ReadOnlyConversionBuilder.BuildConversion(
                symbol,
                param,
                param.Type,
                "_",
                context.SemanticModel,
                syntax);
            if (paramConversion.HasError) {
              var reportTarget =
                  SymbolEqualityComparer.Default.Equals(
                      constMethod.ContainingType,
                      symbol) &&
                  param.Locations.Any(l => l.IsInSource)
                      ? param
                      : (ISymbol) symbol;
              Rules.ReportDiagnostic(
                  context,
                  reportTarget,
                  Rules.UnsafeReadOnlyCast,
                  param.Name,
                  paramConversion.SourceTypeName ?? param.Type.ToDisplayString(),
                  paramConversion.TargetTypeName ?? param.Type.ToDisplayString());
            }
          }
        }
      }

      CheckBridgeConvertibility_(context, syntax, symbol);
    } catch (Exception exception) {
      if (Debugger.IsAttached) {
        throw;
      }

      Rules.ReportExceptionDiagnostic(context, symbol, exception);
    }
  }

  public static void CheckConstMethod(
      SyntaxNodeAnalysisContext context,
      IMethodSymbol methodSymbol) {
    if (!methodSymbol.HasAttribute<ConstAttribute>()) {
      return;
    }

    var containingType = methodSymbol.ContainingType;
    if (containingType == null ||
        !containingType.HasAttribute<GenerateReadOnlyAttribute>()) {
      Rules.ReportDiagnostic(
          context,
          methodSymbol,
          Rules.InvalidConstAttributeUsage,
          methodSymbol.Name,
          $"containing type '{containingType?.Name}' is not annotated with {nameof(GenerateReadOnlyAttribute)}.");
      return;
    }

    var allowInternal = !containingType.IsExternallyVisible();
    var isAccessible = methodSymbol.DeclaredAccessibility == Accessibility.Public ||
                       (allowInternal &&
                        methodSymbol.DeclaredAccessibility == Accessibility.Internal);
    if (!isAccessible) {
      Rules.ReportDiagnostic(
          context,
          methodSymbol,
          Rules.InvalidConstAttributeUsage,
          methodSymbol.Name,
          "it is not accessible enough to be exposed on the generated read-only interface.");
    }
  }

  private static bool IsCanonicalDeclaration_(
      INamedTypeSymbol symbol,
      TypeDeclarationSyntax syntax,
      System.Threading.CancellationToken cancellationToken) {
    var canonical = symbol.DeclaringSyntaxReferences
        .Select(r => r.GetSyntax(cancellationToken) as TypeDeclarationSyntax)
        .Where(s => s is not null)
        .OrderBy(s => s!.SyntaxTree.FilePath, StringComparer.Ordinal)
        .ThenBy(s => s!.SpanStart)
        .FirstOrDefault();

    return canonical == null || ReferenceEquals(canonical, syntax);
  }

  private static void CheckBridgeConvertibility_(
      SyntaxNodeAnalysisContext context,
      TypeDeclarationSyntax syntax,
      INamedTypeSymbol symbol) {
    var model = new RoContainerBuilder(context.SemanticModel.Compilation)
        .Build(symbol);

    foreach (var enumBridge in model.EnumerableBridges) {
      if (enumBridge.IsCovariantlyConvertible) {
        continue;
      }

      var conv = ReadOnlyConversionBuilder.BuildConversion(
          symbol,
          enumBridge.TargetElementType.SymbolForAttributeChecks,
          enumBridge.SourceElementType.TypeSymbol,
          "_",
          context.SemanticModel,
          syntax);
      if (conv.HasError) {
        Rules.ReportDiagnostic(
            context,
            symbol,
            Rules.UnsafeReadOnlyCast,
            symbol.Name,
            conv.SourceTypeName ??
            enumBridge.SourceElementType.TypeSymbol.ToDisplayString(),
            conv.TargetTypeName ??
            enumBridge.TargetElementType.TypeSymbol.ToDisplayString());
      }
    }

    foreach (var bridge in model.CollectionBridges) {
      switch (bridge.Kind) {
        case RoCollectionBridgeKind.ASYNC_ENUMERABLE: {
          var srcType = bridge.SourceTypeArgs[0];
          var tgtType = bridge.TargetTypeArgs[0];
          var conv = ReadOnlyConversionBuilder.BuildConversion(
              symbol,
              tgtType.SymbolForAttributeChecks,
              srcType.TypeSymbol,
              "_",
              context.SemanticModel,
              syntax);
          var isCovariant = srcType.TypeSymbol.IsReferenceType &&
                            conv is { HasError: false, Expression: "_" };
          if (isCovariant) {
            break;
          }

          if (conv.HasError ||
              !ReadOnlyTypeGeneratorUtil.SupportsAsyncEnumerableAdapter(
                  context.SemanticModel.Compilation)) {
            var srcName = srcType.TypeSymbol.ToDisplayString();
            var tgtName = symbol
                .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                    tgtType.TypeSymbol,
                    context.SemanticModel,
                    syntax,
                    tgtType.SymbolForAttributeChecks);
            Rules.ReportDiagnostic(
                context,
                symbol,
                Rules.UnsafeReadOnlyCast,
                symbol.Name,
                $"System.Collections.Generic.IAsyncEnumerable<{srcName}>",
                $"System.Collections.Generic.IAsyncEnumerable<{tgtName}>");
          }
          break;
        }
        case RoCollectionBridgeKind.READ_ONLY_SET: {
          var srcType = bridge.SourceTypeArgs[0];
          var tgtType = bridge.TargetTypeArgs[0];
          var conv = ReadOnlyConversionBuilder.BuildConversion(
              symbol,
              tgtType.SymbolForAttributeChecks,
              srcType.TypeSymbol,
              "_",
              context.SemanticModel,
              syntax);
          if (conv.HasError ||
              !ReadOnlyTypeGeneratorUtil.SupportsReadOnlySetAdapter(
                  context.SemanticModel.Compilation)) {
            var srcName = srcType.TypeSymbol.ToDisplayString();
            var tgtName = symbol
                .GetQualifiedNameAndGenericsOrReadOnlyFromCurrentSymbol(
                    tgtType.TypeSymbol,
                    context.SemanticModel,
                    syntax,
                    tgtType.SymbolForAttributeChecks);
            Rules.ReportDiagnostic(
                context,
                symbol,
                Rules.UnsafeReadOnlyCast,
                symbol.Name,
                $"System.Collections.Generic.IReadOnlySet<{srcName}>",
                $"System.Collections.Generic.IReadOnlySet<{tgtName}>");
          }
          break;
        }
        case RoCollectionBridgeKind.READ_ONLY_DICTIONARY: {
          var srcValType = bridge.SourceTypeArgs[1];
          var tgtValType = bridge.TargetTypeArgs[1];
          if (!tgtValType.MakeConst) {
            break;
          }

          var conv = ReadOnlyConversionBuilder.BuildConversion(
              symbol,
              tgtValType.SymbolForAttributeChecks,
              srcValType.TypeSymbol,
              "_",
              context.SemanticModel,
              syntax);
          if (conv.HasError) {
            Rules.ReportDiagnostic(
                context,
                symbol,
                Rules.UnsafeReadOnlyCast,
                symbol.Name,
                conv.SourceTypeName ?? srcValType.TypeSymbol.ToDisplayString(),
                conv.TargetTypeName ?? tgtValType.TypeSymbol.ToDisplayString());
          }
          break;
        }
      }
    }
  }

  private static void CheckReadOnlyInterfaceNameCollision_(
      SyntaxNodeAnalysisContext context,
      INamedTypeSymbol symbol) {
    var myConstName = symbol.GetConstInterfaceName();
    var scopeMembers = symbol.ContainingType != null
        ? symbol.ContainingType.GetTypeMembers()
        : symbol.ContainingNamespace.GetTypeMembers();

    foreach (var sibling in scopeMembers) {
      if (SymbolEqualityComparer.Default.Equals(sibling, symbol) ||
          sibling.Arity != symbol.Arity ||
          !sibling.HasAttribute<GenerateReadOnlyAttribute>()) {
        continue;
      }

      if (string.Equals(
              sibling.GetConstInterfaceName(),
              myConstName,
              StringComparison.Ordinal)) {
        Rules.ReportDiagnostic(
            context,
            symbol,
            Rules.ReadOnlyInterfaceNameCollision,
            symbol.Name,
            myConstName,
            sibling.Name);
        return;
      }
    }
  }
}