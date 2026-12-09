using System.Linq;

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
}
