using NUnit.Framework;

using readOnly.analyzer;


namespace readOnly.generator;

internal class ConversionTests {
  [Test]
  public void TestNestedGenericCovariantCast() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IWrapper {
          IEnumerable<List<int>> Nested { get; }
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IWrapper : IReadOnlyWrapper {
          System.Collections.Generic.IEnumerable<System.Collections.Generic.IReadOnlyList<int>> IReadOnlyWrapper.Nested => (System.Collections.Generic.IEnumerable<System.Collections.Generic.IReadOnlyList<int>>)(object) Nested;
        }

        public partial interface IReadOnlyWrapper {
          public System.Collections.Generic.IEnumerable<System.Collections.Generic.IReadOnlyList<int>> Nested { get; }
        }

        """);
  }

  [Test]
  public void TestReportsDiagnosticForImpossibleSpanOfReadOnlyType() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;
        using System;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Wrapper {
          [Const]
          public Span<IValue> GetSpan() => default;
        }
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestReportsDiagnosticForImpossibleMemoryOfReadOnlyType() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;
        using System;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Wrapper {
          public Memory<IValue> Mem { get; }
        }
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestReportsDiagnosticForInvariantGenericInterface() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IInvariantBox<T> {
          [Const]
          void Set(T value);
          [Const]
          T Get();
        }

        [GenerateReadOnly]
        public partial class Wrapper {
          public IInvariantBox<IValue> Box { get; }
        }
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestReportsDiagnosticForNonReadOnlyGenericClass() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;

        namespace foo.bar;

        public class PlainBox<T>;

        [GenerateReadOnly]
        public partial class Wrapper {
          public PlainBox<IValue> Box { get; }
        }
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestAllowsKeepMutableTypeOnOtherwiseUnsafeConversion() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;
        using System;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Wrapper {
          [KeepMutableType]
          public Memory<IValue> Mem { get; }
        }
        """);
  }

  [Test]
  public void TestReportsDiagnosticForIncompatibleTypeConstraint() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IInvariantBox<T> {
          [Const]
          void Set(T value);
          [Const]
          T Get();
        }

        [GenerateReadOnly]
        public partial interface IWrapper<T> where T : IInvariantBox<IValue>;
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestReportsDiagnosticOnceForInheritedUnsafeMemberFromPlainBase() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using readOnly.generator;
        using System;

        namespace foo.bar;

        public class PlainBase {
          public Memory<IValue> BaseMem { get; }
        }

        [GenerateReadOnly]
        public partial class Derived : PlainBase;

        public partial class Derived {
          public int Ok => 1;
        }
        """,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestCompilesNestedSetConversionsInsideNullableTupleAndArray() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Item {
          public int Id { get; set; }
        }

        [GenerateReadOnly]
        public partial class SetHost {
          public ISet<Item>? NullableSet { get; set; }
          public (string Name, ISet<Item> Items) NamedTuple { get; set; }
          public ISet<Item>[] ArrayOfSets { get; set; } = [];
        }
        """);
  }
}

