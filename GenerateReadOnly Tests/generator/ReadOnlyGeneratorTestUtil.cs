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

  public static TResult CompileAndInvokeWithGenerated<TResult>(
      string src,
      string typeFullName,
      string methodName) {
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
    driver.RunGeneratorsAndUpdateCompilation(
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

    using var ms = new MemoryStream();
    var emitResult = outputCompilation.Emit(ms);
    Assert.IsTrue(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
    ms.Position = 0;
    var asm = System.Reflection.Assembly.Load(ms.ToArray());
    var type = asm.GetType(typeFullName)!;
    return (TResult) type.GetMethod(methodName)!.Invoke(null, null)!;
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
      params DiagnosticDescriptor[] expected)
    => AssertAnalyzerDiagnostics(Compilation, src, expected);

  public static void AssertAnalyzerDiagnostics(
      CSharpCompilation baseCompilation,
      string src,
      params DiagnosticDescriptor[] expected) {
    var syntaxTree = CSharpSyntaxTree.ParseText(src);
    var compilation = baseCompilation.Clone().AddSyntaxTrees(syntaxTree);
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

  public static GeneratorDriverRunResult AssertCompilesWithGenerated(
      CSharpCompilation baseCompilation,
      string src,
      bool allowWarnings = true) {
    var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
    var syntaxTree = CSharpSyntaxTree.ParseText(src, parseOptions);
    var compilation = baseCompilation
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

  public static CSharpCompilation CreateCompilationWithoutDefaultInterfaceImplementations() {
    const string minimalCoreSrc = """
        namespace System {
          public class Object;
          public class ValueType : Object;
          public class Enum : ValueType;
          public class Attribute;
          public struct Void;
          public struct Boolean;
          public struct Byte;
          public struct Int32;
          public class String;
          public class NotSupportedException;
          [Flags]
          public enum AttributeTargets {
            All = 32767
          }
          public sealed class FlagsAttribute : Attribute;
          public sealed class AttributeUsageAttribute : Attribute {
            public AttributeUsageAttribute(AttributeTargets validOn) {}
            public bool AllowMultiple { get; set; }
            public bool Inherited { get; set; }
          }
        }
        namespace System.Runtime.CompilerServices {
          public static class RuntimeFeature;
        }
        namespace readOnly {
          public class GenerateReadOnlyAttribute : System.Attribute;
          public class ConstAttribute : System.Attribute;
          public class KeepMutableTypeAttribute : System.Attribute;
        }
        """;
    var coreComp = CSharpCompilation.Create(
        "MinimalNetStandard20Core",
        [CSharpSyntaxTree.ParseText(minimalCoreSrc)],
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    using var ms = new MemoryStream();
    var emitResult = coreComp.Emit(ms);
    Assert.IsTrue(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
    ms.Position = 0;
    return CSharpCompilation.Create(
        "testNoDim",
        [ ],
        [MetadataReference.CreateFromStream(ms)]);
  }

  public static CSharpCompilation CreateCompilationWithoutPreNet5Adapters() {
    var runtimeAsmPath = typeof(GenerateReadOnlyAttribute).Assembly.Location;
    var platformRefs = ((string) AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => !string.Equals(p, runtimeAsmPath, StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(path => MetadataReference.CreateFromFile(path))
        .ToArray();

    const string stubRuntimeSrc = """
        using System;
        using System.Collections.Generic;

        namespace readOnly {
          public class GenerateReadOnlyAttribute : Attribute;
          public class ConstAttribute : Attribute;
          public class KeepMutableTypeAttribute : Attribute;
        }

        namespace readOnly.runtime {
          public static class ReadOnlyAdapters {
            public static IEnumerable<TTarget> WrapEnumerable<TSource, TTarget>(
                IEnumerable<TSource> source,
                Func<TSource, TTarget> convert) => throw new NotImplementedException();
            public static IReadOnlyCollection<TTarget> WrapCollection<TSource, TTarget>(
                ICollection<TSource> source,
                Func<TSource, TTarget> convert) => throw new NotImplementedException();
            public static IReadOnlyList<TTarget> WrapList<TSource, TTarget>(
                IList<TSource> source,
                Func<TSource, TTarget> convert) => throw new NotImplementedException();
            public static IReadOnlyList<TTarget> WrapReadOnlyList<TSource, TTarget>(
                IReadOnlyList<TSource> source,
                Func<TSource, TTarget> convert) => throw new NotImplementedException();
          }
        }
        """;

    var rtComp = CSharpCompilation.Create(
        "StubGenerateReadOnlyRuntime",
        [CSharpSyntaxTree.ParseText(stubRuntimeSrc)],
        platformRefs,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    using var ms = new MemoryStream();
    var emitResult = rtComp.Emit(ms);
    Assert.IsTrue(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
    ms.Position = 0;
    return CSharpCompilation.Create(
        "testPreNet5",
        references: platformRefs.Append(MetadataReference.CreateFromStream(ms)));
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