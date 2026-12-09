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

  [Test]
  public void TestConstOutParametersConvertToReadOnly() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IOutHost {
          [Const]
          bool TryGetDirect(out IVal val);
          [Const]
          bool TryGetPair(out (IVal First, int Count) pair);
          [Const]
          bool TryGetNested(out IReadOnlyList<IVal> items);
          [Const]
          bool TryGetMutable([KeepMutableType] out IVal val);
          [Const]
          void GetVoid(out IVal val);
          [Const]
          ref readonly int GetRef(out IVal val);
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IVal : IReadOnlyVal {
          int IReadOnlyVal.X => X;
        }

        public partial interface IReadOnlyVal {
          public int X { get; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IOutHost : IReadOnlyOutHost {
          ref readonly int IReadOnlyOutHost.GetRef(out IReadOnlyVal val) {
            ref readonly var __ro_ret = ref GetRef(out IVal __ro_p0);
            val = __ro_p0;
            return ref __ro_ret;
          }
          void IReadOnlyOutHost.GetVoid(out IReadOnlyVal val) {
            GetVoid(out IVal __ro_p0);
            val = __ro_p0;
          }
          bool IReadOnlyOutHost.TryGetDirect(out IReadOnlyVal val) {
            var __ro_ret = TryGetDirect(out IVal __ro_p0);
            val = __ro_p0;
            return __ro_ret;
          }
          bool IReadOnlyOutHost.TryGetMutable(out IVal val) => TryGetMutable(out val);
          bool IReadOnlyOutHost.TryGetNested(out System.Collections.Generic.IReadOnlyList<IReadOnlyVal> items) {
            var __ro_ret = TryGetNested(out System.Collections.Generic.IReadOnlyList<IVal> __ro_p0);
            items = (System.Collections.Generic.IReadOnlyList<IReadOnlyVal>)(object) __ro_p0;
            return __ro_ret;
          }
          bool IReadOnlyOutHost.TryGetPair(out (IReadOnlyVal First, int Count) pair) {
            var __ro_ret = TryGetPair(out (IVal First, int Count) __ro_p0);
            pair = __ro_p0 is var __ro_t0 ? ((IReadOnlyVal) __ro_t0.Item1, __ro_t0.Item2) : default;
            return __ro_ret;
          }
        }

        public partial interface IReadOnlyOutHost {
          public ref readonly int GetRef(out IReadOnlyVal val);
          public void GetVoid(out IReadOnlyVal val);
          public bool TryGetDirect(out IReadOnlyVal val);
          public bool TryGetMutable(out IVal val);
          public bool TryGetNested(out System.Collections.Generic.IReadOnlyList<IReadOnlyVal> items);
          public bool TryGetPair(out (IReadOnlyVal First, int Count) pair);
        }

        """);
  }

  [Test]
  public void TestConstOutParametersCompileWithInheritedGenericAndAdapters() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;
        using System;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IOutBase<T> {
          [Const]
          bool TryGetPair(out (T First, int Count) pair);
        }

        [GenerateReadOnly]
        public partial class OutSub : IOutBase<IVal> {
          private readonly IVal val_ = new ValImpl();
          private readonly int num_ = 42;
          [Const]
          public bool TryGetDirect(out IVal val) {
            val = this.val_;
            return true;
          }
          [Const]
          public bool TryGetPair(out (IVal First, int Count) pair) {
            pair = (this.val_, 1);
            return true;
          }
          [Const]
          public bool TryGetList(out IReadOnlyList<IVal> list) {
            list = [this.val_];
            return true;
          }
          [Const]
          public bool TryGetMutable([KeepMutableType] out IVal val) {
            val = this.val_;
            return true;
          }
          [Const]
          public ref readonly int GetRef(out IVal val) {
            val = this.val_;
            return ref this.num_;
          }
        }

        public sealed class ValImpl : IVal {
          public int X { get; set; }
        }

        public static class Consumer {
          public static int Read(OutSub sub) {
            IReadOnlyOutSub ro = sub;
            ro.TryGetDirect(out IReadOnlyVal v);
            ro.TryGetPair(out (IReadOnlyVal First, int Count) p);
            ro.TryGetList(out IReadOnlyList<IReadOnlyVal> list);
            ro.TryGetMutable(out IVal mutable);
            ref readonly int num = ref ro.GetRef(out IReadOnlyVal r);
            return v.X + p.First.X + list[0].X + mutable.X + num + r.X;
          }
        }
        """);
  }

  [Test]
  public void TestReportsDiagnosticForImpossibleConstOutParameter() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using System;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial class OutHost {
          [Const]
          public bool TryGetBad(out Memory<IVal> mem) {
            mem = default;
            return false;
          }
          [Const]
          public bool TryGetBadTuple(out (int Id, Memory<IVal> Mem) pair) {
            pair = default;
            return false;
          }
          [Const]
          public bool TryGetMutable([KeepMutableType] out Memory<IVal> mem) {
            mem = default;
            return false;
          }
        }
        """,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast);
  }
}

