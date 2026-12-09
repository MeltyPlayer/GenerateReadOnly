using NUnit.Framework;

using readOnly.analyzer;

namespace readOnly.generator;

internal class AdapterConversionTests {
  [Test]
  public void TestCompilesAllCollectionAdaptersAndNullableTupleArrayConversions() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;
        using System;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IItem {
          string Name { get; set; }
        }

        [GenerateReadOnly]
        public partial struct RoStruct {
          public int Id { get; set; }
        }

        [GenerateReadOnly]
        public partial interface ICovBox<out T> {
          T Get();
        }

        [GenerateReadOnly]
        public partial class ItemImpl : IItem {
          public string Name { get; set; } = "";
        }

        [GenerateReadOnly]
        public partial class AdapterHost {
          public Memory<int>? OptionalMem { get; set; }
          public RoStruct? OptionalStruct { get; set; }
          public IList<RoStruct>? NullableStructList { get; set; }
          public IItem? NullableItem { get; set; }
          public (int Id, RoStruct? Opt, (string Key, IItem Item) Inner) NestedTuple { get; set; }

          public IItem[] RefArray { get; set; } = [];
          public RoStruct[] StructArray { get; set; } = [];
          public (int, IItem)[] TupleArray { get; set; } = [];

          public IEnumerable<RoStruct> RoStructSeq { get; set; } = [];
          public ICollection<RoStruct> StructCollection { get; set; } = [];
          public IReadOnlyCollection<RoStruct> StructRoCollection { get; set; } = [];
          public List<RoStruct> StructList { get; set; } = [];
          public IReadOnlyList<RoStruct> StructRoList { get; set; } = [];

          public HashSet<int> IntHashSet { get; set; } = [];
          public ISet<IItem> ItemSet { get; set; } = new HashSet<IItem>();
          public IReadOnlySet<IItem> RoItemSet { get; set; } = new HashSet<IItem>();

          public Dictionary<string, IItem> ValueDict { get; set; } = new();
          public IReadOnlyDictionary<string, RoStruct> RoValueDict { get; set; } =
              new Dictionary<string, RoStruct>();
          public Dictionary<IItem, int> KeyedDict { get; set; } = new();
          public IReadOnlyDictionary<IItem, RoStruct> RoKeyedDict { get; set; } =
              new Dictionary<IItem, RoStruct>();
          public Dictionary<string, int> PlainDict { get; set; } = new();
          public IReadOnlyDictionary<string, int> PlainRoDict { get; set; } =
              new Dictionary<string, int>();
          public IReadOnlySet<int> PlainRoSet { get; set; } = new HashSet<int>();

          public ICovBox<IItem>? Box { get; set; }
          public ICovBox<int> IntBox { get; set; } = null!;
          public Memory<int> IntMem { get; set; }
          public (int, Memory<int>) NestedMemTuple { get; set; }
          public ref readonly int GetRef(ref int x) => ref x;
        }
        """);
  }

  [Test]
  public void TestReportsUnsafeConversionAcrossCompoundTypesAndFallsBackCleanly() {
    ReadOnlyGeneratorTestUtil.AssertDiagnostics(
        """
        using readOnly;
        using System;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IItem;

        [GenerateReadOnly]
        public partial interface IInvBox<T> {
          [Const]
          T Get();
          [Const]
          void Set(T v);
        }

        [GenerateReadOnly]
        public partial class UnsafeHost {
          public Memory<IItem> Mem { get; }
          public RoPair? OptPair { get; }
          public (int, Memory<IItem>) BadTuple { get; }
          public RoStruct[,] Matrix { get; set; } = new RoStruct[1, 1];
          public Memory<IItem>[] BadArray { get; set; } = [];
          public IList<Memory<IItem>> BadList { get; set; } = [];
          public Dictionary<string, Memory<IItem>> BadValDict { get; set; } = new();
          public Dictionary<Memory<IItem>, int> BadKeyDict { get; set; } = new();
          public IInvBox<IItem> InvBox { get; set; } = null!;
        }

        [GenerateReadOnly]
        public partial struct RoStruct;

        public struct RoPair {
          public int X;
        }
        """,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast);
  }

  [Test]
  public void TestGeneratorFallbackExpressionWhenConversionHasError() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IItem;

        [GenerateReadOnly]
        public partial class UnsafeHost {
          public Memory<IItem> Mem { get; set; }
          public ref IItem RefItem => throw new NotImplementedException();
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IItem : IReadOnlyItem;

        public partial interface IReadOnlyItem;

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial class UnsafeHost : IReadOnlyUnsafeHost {
          System.ReadOnlyMemory<IReadOnlyItem> IReadOnlyUnsafeHost.Mem => (System.ReadOnlyMemory<IReadOnlyItem>)(object) Mem;
          ref readonly IReadOnlyItem IReadOnlyUnsafeHost.RefItem => (IReadOnlyItem)(object) RefItem;
        }

        public partial interface IReadOnlyUnsafeHost {
          public System.ReadOnlyMemory<IReadOnlyItem> Mem { get; }
          public ref readonly IReadOnlyItem RefItem { get; }
        }

        """);
  }

  [Test]
  public void TestGatesUnavailableAsyncEnumerableAndSetAdaptersWithGro005WhileAllowingCovariance() {
    var preNet5Compilation = ReadOnlyGeneratorTestUtil
        .CreateCompilationWithoutPreNet5Adapters();
    const string src = """
        using readOnly;
        using System.Collections.Generic;
        using System.Threading;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class RefItem {
          public int X { get; set; }
        }

        [GenerateReadOnly]
        public partial struct ValStruct {
          public int X { get; set; }
        }

        [GenerateReadOnly]
        public partial class AsyncBase<T> : IAsyncEnumerable<T> {
          public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => null!;
        }

        [GenerateReadOnly]
        public partial class SetBase<T> : IReadOnlySet<T> {
          public int Count => 0;
          public bool Contains(T item) => false;
          public bool IsProperSubsetOf(IEnumerable<T> other) => false;
          public bool IsProperSupersetOf(IEnumerable<T> other) => false;
          public bool IsSubsetOf(IEnumerable<T> other) => false;
          public bool IsSupersetOf(IEnumerable<T> other) => false;
          public bool Overlaps(IEnumerable<T> other) => false;
          public bool SetEquals(IEnumerable<T> other) => false;
          public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>) []).GetEnumerator();
          System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        [GenerateReadOnly]
        public partial class CovariantAsyncSub : AsyncBase<RefItem>;

        [GenerateReadOnly]
        public partial class StructAsyncSub : AsyncBase<ValStruct>;

        [GenerateReadOnly]
        public partial class RefSetSub : SetBase<RefItem>;
        """;

    ReadOnlyGeneratorTestUtil.AssertAnalyzerDiagnostics(
        preNet5Compilation,
        src,
        Rules.UnsafeReadOnlyCast,
        Rules.UnsafeReadOnlyCast);

    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        preNet5Compilation,
        src);
  }
}
