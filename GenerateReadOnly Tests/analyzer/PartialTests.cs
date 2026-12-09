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
}
