using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using NUnit.Framework;

namespace readOnly.generator;

internal class IncrementalPipelineTests {
  [Test]
  public void TestForAttributeWithMetadataNameAndCompilation() {
    var result = ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using RoAttr = readOnly.GenerateReadOnlyAttribute;

        [readOnly.GenerateReadOnly]
        public partial class GlobalType {
          public int A { get; set; }
        }

        namespace other.attr {
          [System.AttributeUsage(System.AttributeTargets.Class)]
          public sealed class GenerateReadOnlyAttribute : System.Attribute;

          [GenerateReadOnly]
          public class UnrelatedType {
            public int Ignored { get; set; }
          }
        }

        namespace foo.bar {
          [readOnly.GenerateReadOnly]
          public partial class QualifiedType {
            public int B { get; set; }
          }

          [RoAttr]
          public partial class AliasedType {
            public int C { get; set; }
          }

          [readOnly.GenerateReadOnly]
          public partial class MultiPartType {
            public int D { get; set; }
          }

          public partial class MultiPartType {
            public int E { get; set; }
          }
        }
        """);

    var hintNames = result.Results
        .SelectMany(r => r.GeneratedSources)
        .Select(s => s.HintName)
        .OrderBy(n => n)
        .ToArray();

    CollectionAssert.AreEqual(
        new[] {
            "foo.bar.AliasedType_0_readOnly.g.cs",
            "foo.bar.MultiPartType_0_readOnly.g.cs",
            "foo.bar.QualifiedType_0_readOnly.g.cs",
            "global.GlobalType_0_readOnly.g.cs",
        },
        hintNames);
  }

  [Test]
  public void TestIncrementalDriverCachesUnchangedOutputsAndUpdatesOnSignatureChange() {
    var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
    var compilationOptions = new CSharpCompilationOptions(
        OutputKind.DynamicallyLinkedLibrary,
        nullableContextOptions: NullableContextOptions.Enable);

    var src1 = """
        using readOnly;

        namespace foo;

        [GenerateReadOnly]
        public partial class Sample {
          public int Value { get; set; }
          public int Helper() => 1;
        }
        """;
    var src2 = """
        using readOnly;

        namespace foo;

        [GenerateReadOnly]
        public partial class Sample {
          public int Value { get; set; }
          public int Helper() => 2;
        }

        public class Unrelated {
          public int X => 3;
        }
        """;
    var src3 = """
        using readOnly;

        namespace foo;

        [GenerateReadOnly]
        public partial class Sample {
          public string Value { get; set; } = "";
          public int Helper() => 2;
        }
        """;

    var tree1 = CSharpSyntaxTree.ParseText(src1, parseOptions);
    var comp1 = ReadOnlyGeneratorTestUtil.Compilation
        .Clone()
        .WithOptions(compilationOptions)
        .AddSyntaxTrees(tree1);

    GeneratorDriver driver = CSharpGeneratorDriver.Create(
        [new ReadOnlyTypeGenerator().AsSourceGenerator()],
        parseOptions: parseOptions,
        driverOptions: new GeneratorDriverOptions(
            IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true));

    driver = driver.RunGenerators(comp1);
    var res1 = driver.GetRunResult().Results.Single();
    Assert.AreEqual(1, res1.GeneratedSources.Length);

    var tree2 = CSharpSyntaxTree.ParseText(src2, parseOptions);
    var comp2 = comp1.ReplaceSyntaxTree(tree1, tree2);
    driver = driver.RunGenerators(comp2);
    var res2 = driver.GetRunResult().Results.Single();
    var cachedReasons = res2.TrackedOutputSteps
        .SelectMany(kv => kv.Value)
        .SelectMany(s => s.Outputs)
        .Select(o => o.Reason)
        .ToArray();
    Assert.IsNotEmpty(cachedReasons);
    Assert.IsTrue(
        cachedReasons.All(r => r is IncrementalStepRunReason.Cached
                                 or IncrementalStepRunReason.Unchanged));

    var tree3 = CSharpSyntaxTree.ParseText(src3, parseOptions);
    var comp3 = comp2.ReplaceSyntaxTree(tree2, tree3);
    driver = driver.RunGenerators(comp3);
    var res3 = driver.GetRunResult().Results.Single();
    var modifiedReasons = res3.TrackedOutputSteps
        .SelectMany(kv => kv.Value)
        .SelectMany(s => s.Outputs)
        .Select(o => o.Reason)
        .ToArray();
    Assert.Contains(IncrementalStepRunReason.Modified, modifiedReasons);
    StringAssert.Contains(
        "string Value { get; }",
        res3.GeneratedSources.Single().SourceText.ToString());
  }

  [Test]
  public void TestFilterRejectsInvalidTargetsAndDeduplicatesDoubleAttributedPartial() {
    var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
    var tree = CSharpSyntaxTree.ParseText(
        """
        using readOnly;

        namespace foo;

        [GenerateReadOnly]
        public class NonPartial {
          public int A { get; set; }
        }

        [GenerateReadOnly]
        public static partial class StaticClass {
          public static int B => 1;
        }

        [GenerateReadOnly]
        public ref partial struct RefStruct {
          public int C => 1;
        }

        [GenerateReadOnly]
        public partial class TwiceAttributed {
          public int First { get; set; }
        }

        [GenerateReadOnly]
        public partial class TwiceAttributed {
          public int Second { get; set; }
        }
        """,
        parseOptions);

    var compilation = ReadOnlyGeneratorTestUtil.Compilation
        .Clone()
        .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
        .AddSyntaxTrees(tree);

    var driver = CSharpGeneratorDriver.Create(
        [new ReadOnlyTypeGenerator().AsSourceGenerator()],
        parseOptions: parseOptions);
    var runResult = driver.RunGenerators(compilation).GetRunResult();
    var sources = runResult.Results.Single().GeneratedSources;

    Assert.AreEqual(1, sources.Length);
    Assert.AreEqual("foo.TwiceAttributed_0_readOnly.g.cs", sources[0].HintName);
  }
}
