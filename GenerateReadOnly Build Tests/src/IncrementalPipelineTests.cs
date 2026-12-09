using NUnit.Framework;

using RoAttr = readOnly.GenerateReadOnlyAttribute;

[readOnly.GenerateReadOnly]
public partial class GlobalNamespaceRoType {
  public int Value { get; set; }
}

namespace build.otherAttr {
  [System.AttributeUsage(System.AttributeTargets.Class)]
  public sealed class GenerateReadOnlyAttribute : System.Attribute;

  // Should be ignored by readOnly's generator (not partial, different attribute).
  [GenerateReadOnly]
  public class UnrelatedAttributedType {
    public int Value { get; set; }
  }
}

namespace build {
  [readOnly.GenerateReadOnly]
  public partial class QualifiedAttrType {
    public int X { get; set; }
  }

  [RoAttr]
  public partial class AliasedAttrType {
    public int Y { get; set; }
  }

  [readOnly.GenerateReadOnly]
  public partial class MultiPartialAttrType {
    public int A { get; set; }
  }

  public partial class MultiPartialAttrType {
    public int B { get; set; }
  }

  public class IncrementalPipelineTests {
    [Test]
    public void TestQualifiedAliasedMultiPartialAndGlobalTypesCompileAndRun() {
      IReadOnlyGlobalNamespaceRoType globalRo =
          new GlobalNamespaceRoType { Value = 1 };
      Assert.AreEqual(1, globalRo.Value);

      IReadOnlyQualifiedAttrType qualified =
          new QualifiedAttrType { X = 2 };
      Assert.AreEqual(2, qualified.X);

      IReadOnlyAliasedAttrType aliased =
          new AliasedAttrType { Y = 3 };
      Assert.AreEqual(3, aliased.Y);

      IReadOnlyMultiPartialAttrType multi =
          new MultiPartialAttrType { A = 4, B = 5 };
      Assert.AreEqual(4, multi.A);
      Assert.AreEqual(5, multi.B);
    }
  }
}
