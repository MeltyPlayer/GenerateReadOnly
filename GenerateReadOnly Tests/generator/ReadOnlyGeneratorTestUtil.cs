using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using NUnit.Framework;

using readOnly.analyzer;
using readOnly.util.asserts;


namespace readOnly.generator;

internal static class ReadOnlyGeneratorTestUtil {
  public static CSharpCompilation Compilation =
      CSharpCompilation
          .Create("test")
          .AddReferences(
              ((string) AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
              .Split(Path.PathSeparator)
              .Append(typeof(GenerateReadOnlyAttribute).Assembly.Location)
              .Distinct(StringComparer.OrdinalIgnoreCase)
              .Select(path => MetadataReference.CreateFromFile(path)));

  public static void AssertGenerated(string src, params string[] expected) {
    var actual = ParseReadOnlyTypeCandidates(src, out var semanticModel)
        .Select(symbolAndSyntax
                    => ReadOnlyTypeGenerator
                       .GenerateSourceForNamedType(
                           symbolAndSyntax.namedTypeSymbol,
                           semanticModel,
                           symbolAndSyntax.declarationSyntax)
                       .ReplaceLineEndings());

    CollectionAssert.AreEqual(
        expected.Select(e => e.ReplaceLineEndings()),
        actual);
  }

  public static GeneratorDriverRunResult AssertCompilesWithGenerated(
      string src,
      bool allowWarnings = true) {
    var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
    var syntaxTree = CSharpSyntaxTree.ParseText(src, parseOptions);
    var compilation = Compilation
        .Clone()
        .WithOptions(new CSharpCompilationOptions(
                         OutputKind.DynamicallyLinkedLibrary,
                         nullableContextOptions: NullableContextOptions.Enable))
        .AddSyntaxTrees(syntaxTree);

    var driver = CSharpGeneratorDriver.Create(
        [new ReadOnlyTypeGenerator().AsSourceGenerator()],
        parseOptions: parseOptions);
    var updatedDriver = driver.RunGeneratorsAndUpdateCompilation(
        compilation,
        out var outputCompilation,
        out var generatorDiagnostics);

    var genErrors = generatorDiagnostics
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .ToArray();
    Assert.IsEmpty(
        genErrors,
        "Generator errors:\n" +
        string.Join("\n", genErrors.Select(d => d.ToString())));

    var compileDiagnostics = outputCompilation
        .GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error ||
                    (!allowWarnings && d.Severity == DiagnosticSeverity.Warning))
        .ToArray();
    Assert.IsEmpty(
        compileDiagnostics,
        "Compilation diagnostics:\n" +
        string.Join("\n", compileDiagnostics.Select(d => d.ToString())));

    return updatedDriver.GetRunResult();
  }

  public static void AssertGeneratedAndCompiles(
      string src,
      params string[] expected) {
    AssertGenerated(src, expected);
    AssertCompilesWithGenerated(src);
  }

  public static void AssertDiagnostics(
      string src,
      params DiagnosticDescriptor[] expected)
    => AssertAnalyzerDiagnostics(src, expected);

  public static void AssertAnalyzerDiagnostics(
      string src,
      params DiagnosticDescriptor[] expected) {
    var syntaxTree = CSharpSyntaxTree.ParseText(src);
    var compilation = Compilation.Clone().AddSyntaxTrees(syntaxTree);
    var withAnalyzers = compilation.WithAnalyzers(
        ImmutableArray.Create<DiagnosticAnalyzer>(
            new GenerateReadOnlyAnalyzer()));
    var actual = withAnalyzers
        .GetAnalyzerDiagnosticsAsync()
        .GetAwaiter()
        .GetResult()
        .Select(d => d.Descriptor)
        .ToArray();

    CollectionAssert.AreEqual(expected, actual);
  }

  private static IEnumerable<(INamedTypeSymbol namedTypeSymbol,
          TypeDeclarationSyntax declarationSyntax)>
      ParseReadOnlyTypeCandidates(string src, out SemanticModel semanticModel) {
    var syntaxTree = CSharpSyntaxTree.ParseText(src);
    var compilation = Compilation.Clone()
                                 .AddSyntaxTrees(syntaxTree);

    semanticModel = compilation.GetSemanticModel(syntaxTree);
    var localSemanticModel = semanticModel;

    return syntaxTree
           .GetRoot()
           .DescendantTokens()
           .Where(t => t is {
               Text: "GenerateReadOnly",
               Parent.Parent: AttributeSyntax
           })
           .Select(t => t.Parent?.Parent as AttributeSyntax)
           .Where(attributeSyntax => attributeSyntax != null)
           .Select(attributeSyntax => {
                     var attributeListSyntax
                         = Asserts.AsA<AttributeListSyntax>(
                             attributeSyntax!.Parent!);
                     var declarationSyntax
                         = Asserts.AsA<TypeDeclarationSyntax>(
                             attributeListSyntax.Parent!);

                     var namedTypeSymbol = Asserts.AsA<INamedTypeSymbol>(
                         localSemanticModel.GetDeclaredSymbol(
                             declarationSyntax)!);

                     return (namedTypeSymbol, declarationSyntax);
                   });
  }
}