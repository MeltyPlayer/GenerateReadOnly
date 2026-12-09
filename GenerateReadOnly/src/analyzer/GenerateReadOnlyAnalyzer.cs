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
        Rules.UnsafeReadOnlyCast
    );

  public override void Initialize(AnalysisContext context) {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();

    context.RegisterSyntaxNodeAction(
        syntaxNodeContext => {
          var syntax = syntaxNodeContext.Node as TypeDeclarationSyntax;

          var symbol =
              syntaxNodeContext.SemanticModel.GetDeclaredSymbol(syntax!);
          if (symbol is not INamedTypeSymbol namedTypeSymbol) {
            return;
          }

          CheckType(syntaxNodeContext, syntax!, namedTypeSymbol);
        },
        SyntaxKind.ClassDeclaration,
        SyntaxKind.StructDeclaration,
        SyntaxKind.InterfaceDeclaration);
  }

  public static void CheckType(
      SyntaxNodeAnalysisContext context,
      TypeDeclarationSyntax syntax,
      INamedTypeSymbol symbol) {
    try {
      if (!symbol.HasAttribute<GenerateReadOnlyAttribute>()) {
        return;
      }

      if (!syntax.IsPartial()) {
        Rules.ReportDiagnostic(
            context,
            symbol,
            Rules.TypeMustBePartial);
        return;
      }

      var containingType = symbol.ContainingType;
      while (containingType != null) {
        var typeDeclarationSyntax =
            containingType.DeclaringSyntaxReferences[0].GetSyntax() as
                TypeDeclarationSyntax;

        if (!typeDeclarationSyntax!.IsPartial()) {
          Rules.ReportDiagnostic(
              context,
              symbol,
              Rules.ParentTypeMustBePartial);
        }

        containingType = containingType.ContainingType;
      }

      var unusedAdapters = new HashSet<RoAdapterKind>();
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
              syntax,
              unusedAdapters);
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

      foreach (var member in symbol.ParseMembersDeclaredOnly()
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
            unusedAdapters,
            returnRefKind);
        if (conversion.HasError) {
          Rules.ReportDiagnostic(
              context,
              member,
              Rules.UnsafeReadOnlyCast,
              member.Name,
              conversion.SourceTypeName ?? returnType.ToDisplayString(),
              conversion.TargetTypeName ?? returnType.ToDisplayString());
        }
      }
    } catch (Exception exception) {
      if (Debugger.IsAttached) {
        throw;
      }

      Rules.ReportExceptionDiagnostic(context, symbol, exception);
    }
  }
}