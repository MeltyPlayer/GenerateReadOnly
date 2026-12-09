using NUnit.Framework;

using readOnly.generator;

namespace readOnly.analyzer;

internal class PartialTests {
  [Test]
  public void TestReportsDiagnosticForTypeWithoutPartial() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public class Foo;
        """,
        Rules.TypeMustBePartial);
  }

  [Test]
  [TestCase("public interface IFoo;")]
  [TestCase("public record Foo;")]
  [TestCase("public record struct Foo;")]
  [TestCase("public struct Foo;")]
  public void TestReportsDiagnosticForNonPartialInterfaceRecordAndStruct(
      string decl) {
    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        $$"""
          using readOnly;

          namespace foo.bar;

          [GenerateReadOnly]
          {{decl}}
          """,
        Rules.TypeMustBePartial);
  }

  [Test]
  public void TestReportsDiagnosticForParentWithoutPartial() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;

        namespace foo.bar;

        public class Parent {
          [GenerateReadOnly]
          public partial class Child;
        }
        """,
        Rules.ParentTypeMustBePartial);
  }

  [Test]
  [TestCase("public static partial class Foo;")]
  [TestCase("public ref partial struct Foo;")]
  public void TestReportsDiagnosticForUnsupportedTargetTypes(string decl) {
    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        $$"""
          using readOnly;

          namespace foo.bar;

          [GenerateReadOnly]
          {{decl}}
          """,
        Rules.UnsupportedTargetType);
  }

  [Test]
  public void TestReportsDiagnosticForReadOnlyNameCollision() {
    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IBar;

        [GenerateReadOnly]
        public partial class Bar;
        """,
        Rules.ReadOnlyInterfaceNameCollision,
        Rules.ReadOnlyInterfaceNameCollision);
  }

  [Test]
  public void TestReportsDiagnosticForInaccessibleConstMethod() {
    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Foo {
          [Const]
          private int Secret() => 0;

          [Const]
          internal int InternalSecret() => 0;
        }
        """,
        Rules.InvalidConstAttributeUsage,
        Rules.InvalidConstAttributeUsage);
  }

  [Test]
  public void TestReportsDiagnosticForConstMethodInNonGenerateReadOnlyType() {
    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        """
        using readOnly;

        namespace foo.bar;

        public class Plain {
          [Const]
          public int Method() => 0;
        }
        """,
        Rules.InvalidConstAttributeUsage);
  }

  [Test]
  public void TestReportsDiagnosticForInterfaceWhenRuntimeLacksDefaultImplementations() {
    var noDimCompilation = ReadOnlyGeneratorTestUtil
        .CreateCompilationWithoutDefaultInterfaceImplementations();
    const string src = """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IFoo {
          int Value { get; set; }
        }

        [GenerateReadOnly]
        public partial class Bar {
          public int Value { get; set; }
        }
        """;

    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        noDimCompilation,
        src,
        Rules.UnsupportedTargetType);

    var runResult = ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        noDimCompilation,
        src);
    Assert.AreEqual(1, runResult.GeneratedTrees.Length);
  }

  [Test]
  public void TestRuleDiagnosticIdsUseGroPrefix() {
    Assert.AreEqual("GRO001", Rules.TypeMustBePartial.Id);
    Assert.AreEqual("GRO002", Rules.ParentTypeMustBePartial.Id);
    Assert.AreEqual("GRO003", Rules.Exception.Id);
    Assert.AreEqual("GRO004", Rules.UnsupportedTargetType.Id);
    Assert.AreEqual("GRO005", Rules.UnsafeReadOnlyCast.Id);
    Assert.AreEqual("GRO006", Rules.ReadOnlyInterfaceNameCollision.Id);
    Assert.AreEqual("GRO007", Rules.InvalidConstAttributeUsage.Id);
  }
}
