using NUnit.Framework;

namespace readOnly.generator;

internal class GenericDisambiguationAndFormattingTests {
  [Test]
  public void TestConstructedGenericParentsWithIndexersRefReadonlyAndParamsCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IA<T> {
          T this[int i] { get; set; }
          ref readonly int RefProp { get; }
          [Const]
          T? Combine(T? item, string? tag = null, params int[] extra);
        }

        [GenerateReadOnly]
        public partial interface IB<T> {
          T this[int i] { get; set; }
          ref readonly int RefProp { get; }
          [Const]
          T? Combine(T? item, string? tag = null, params int[] extra);
        }

        [GenerateReadOnly]
        public partial interface ICombined<T> : IA<T>, IB<T>;

        [GenerateReadOnly]
        public partial interface IChild : ICombined<IChild>;

        [GenerateReadOnly]
        public partial interface ITopIndexer<TSelf> where TSelf : ITopIndexer<TSelf> {
          TSelf this[int index] { get; set; }
        }

        [GenerateReadOnly]
        public partial interface ITopIndexer : ITopIndexer<ITopIndexer>;

        [GenerateReadOnly]
        public partial interface ISubIndexer : ITopIndexer, ITopIndexer<ISubIndexer>;
        """);
  }

  [Test]
  public void TestInternalOverlappingInterfacesAndClassesDisambiguateCleanly() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        internal partial interface ILeft {
          int Value { get; set; }
          [Const]
          int Compute();
        }

        [GenerateReadOnly]
        internal partial interface IRight {
          int Value { get; set; }
          [Const]
          int Compute();
        }

        [GenerateReadOnly]
        internal partial class CombinedImpl : ILeft, IRight {
          public int Value { get; set; }
          [Const]
          public int Compute() => 7;
        }
        """);
  }

  [Test]
  public void TestCovariantGenericInterfaceCollisionCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IBox<out T> {
          [Const]
          T Unwrap();
        }

        [GenerateReadOnly]
        public partial interface IBaseBox {
          [Const]
          IBox<IBaseBox> Make();
        }

        [GenerateReadOnly]
        public partial interface IDerivedBox : IBaseBox {
          [Const]
          new IBox<IDerivedBox> Make();
        }

        [GenerateReadOnly]
        public partial class BoxHost : IDerivedBox {
          [Const]
          public IBox<IDerivedBox> Make() => null!;
        }

        public static class BoxConsumer {
          public static void Check(BoxHost host) {
            IReadOnlyBoxHost ro = host;
            IBaseBox baseBox = host;
            _ = ro.Make();
            _ = baseBox.Make();
          }
        }
        """);
  }

  [Test]
  public void TestExtendedNumericAndControlCharacterDefaultValuesCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """"
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IDefaults {
          [Const]
          void Accept(
              long l = -42L,
              ulong ul = 42UL,
              uint ui = 7U,
              float ninf = float.NegativeInfinity,
              double dnan = double.NaN,
              double dninf = double.NegativeInfinity,
              string escaped = "a\0b\ac\bd\fe\rf\vg\u001B",
              char nul = '\0');
        }
        """");
  }

  [Test]
  public void TestKeepMutableTypeReturnTypeOnConstructedGenericCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IMatrix<[KeepMutableType] TMutable, TReadOnly>
            where TMutable : IMatrix<TMutable, TReadOnly>, TReadOnly
            where TReadOnly : IReadOnlyMatrix<TMutable, TReadOnly> {
          [Const]
          new TMutable Clone();

          [Const]
          new TMutable CloneAndAdd(TReadOnly other);
        }

        [GenerateReadOnly]
        public partial interface IMatrix4x4
            : IMatrix<IMatrix4x4, IReadOnlyMatrix4x4> {
          [Const]
          new IMatrix4x4 CloneAndTranspose();
        }
        """);
  }

  [Test]
  public void TestDirectReadOnlyCrtpHierarchyWithOutAndParamsArrayCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System;
        using System.Collections.Generic;
        using readOnly;

        namespace foo.bar;

        using GMSysIoObj =
            IReadOnlyTreeIoObject<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;
        using GMSysDir =
            IReadOnlyTreeDirectory<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;
        using GMSysFile =
            IReadOnlyTreeFile<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;

        [GenerateReadOnly]
        public partial interface ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            : IEquatable<TIoObject>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          string FullPath { get; }
          ReadOnlySpan<char> Name { get; }
          [Const]
          TDirectory AssertGetParent();
          [Const]
          bool TryGetParent(out TDirectory parent);
          [Const]
          IEnumerable<TDirectory> GetAncestry();
        }

        [GenerateReadOnly]
        public partial interface ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          [Const]
          TFile AssertGetExistingFile(ReadOnlySpan<char> path);
          [Const]
          IEnumerable<TFile> GetExistingFiles();
          [Const]
          bool TryToGetExistingFileWithFileType(
              string pathWithoutExtension,
              out TFile outFile,
              params TFileType[] fileTypes);
        }

        [GenerateReadOnly]
        public partial interface ITreeFile<TIoObject, TDirectory, TFile, TFileType>
            : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          string FileType { get; }
        }

        [GenerateReadOnly]
        public partial interface ITreeIoObject
            : ITreeIoObject<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ITreeDirectory
            : ITreeIoObject,
              ITreeDirectory<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ITreeFile
            : ITreeIoObject,
              ITreeFile<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ISystemIoObject : ITreeIoObject, GMSysIoObj {
          bool Exists { get; }
        }

        [GenerateReadOnly]
        public partial interface ISystemDirectory
            : ISystemIoObject, ITreeDirectory, GMSysDir {
          bool Create();
        }

        [GenerateReadOnly]
        public partial interface ISystemFile
            : ISystemIoObject, ITreeFile, GMSysFile {
          bool Delete();
        }

        public sealed class SysDir : ISystemDirectory {
          public string FullPath => "";
          public ReadOnlySpan<char> Name => default;
          public bool Exists => true;
          public bool Create() => true;
          public ISystemDirectory AssertGetParent() => this;
          public bool TryGetParent(out ISystemDirectory parent) {
            parent = this;
            return true;
          }
          public IEnumerable<ISystemDirectory> GetAncestry() => [];
          public ISystemFile AssertGetExistingFile(ReadOnlySpan<char> path) => null!;
          public IEnumerable<ISystemFile> GetExistingFiles() => [];
          public bool TryToGetExistingFileWithFileType(
              string pathWithoutExtension,
              out ISystemFile outFile,
              params string[] fileTypes) {
            outFile = null!;
            return false;
          }
          public bool Equals(IReadOnlyTreeIoObject? other) => false;
          public bool AllEqualsWork(SysDir other) =>
              ((ISystemIoObject) this).Equals((ISystemIoObject) other) &&
              ((IReadOnlySystemIoObject) this).Equals((IReadOnlySystemIoObject) other) &&
              ((ITreeIoObject) this).Equals((ITreeIoObject) other) &&
              ((IReadOnlyTreeIoObject) this).Equals((IReadOnlyTreeIoObject) other);
        }
        """);
  }

  [Test]
  public void TestGenericCollectionWithBuiltInSetTupleBridgesEnumerableCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System.Collections;
        using System.Collections.Generic;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IMyCollection<out T> : IEnumerable<T> {
          new int Count { get; }
          void Clear();
        }

        [GenerateReadOnly]
        public partial interface ISetDict<TKey, TValue>
            : IMyCollection<(TKey Key, ISet<TValue> Value)> {
          new ISet<TValue> this[TKey key] { get; }
          void Add(TKey key, TValue value);
        }

        public sealed class SetDict<TKey, TValue> : ISetDict<TKey, TValue>
            where TKey : notnull {
          private readonly Dictionary<TKey, ISet<TValue>> impl_ = new();
          public int Count => this.impl_.Count;
          public void Clear() => this.impl_.Clear();
          public ISet<TValue> this[TKey key] => this.impl_[key];
          public void Add(TKey key, TValue value) {}
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
          public IEnumerator<(TKey Key, ISet<TValue> Value)> GetEnumerator() {
            foreach (var kv in this.impl_) {
              yield return (kv.Key, kv.Value);
            }
          }
        }
        """);
  }

  [Test]
  public void TestIntrinsicNonGenericAndComparisonReadOnlyInterfacesCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Diagnostics.CodeAnalysis;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IItem
            : IComparable,
              IComparable<IItem>,
              IEquatable<IItem>,
              IFormattable,
              ISpanFormattable,
              IUtf8SpanFormattable,
              IServiceProvider,
              IEnumerable {
          int Id { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IItemComparer
            : IComparer,
              IComparer<IItem>,
              IEqualityComparer,
              IEqualityComparer<IItem>;

        public sealed class ItemImpl : IItem {
          public int Id { get; set; }
          public int CompareTo(object? obj) => 0;
          public int CompareTo(IReadOnlyItem? other) => this.Id.CompareTo(other?.Id ?? 0);
          public bool Equals(IReadOnlyItem? other) => other is not null && this.Id == other.Id;
          public string ToString(string? format, IFormatProvider? formatProvider) => this.Id.ToString(format, formatProvider);
          public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => this.Id.TryFormat(destination, out charsWritten, format, provider);
          public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => this.Id.TryFormat(utf8Destination, out bytesWritten, format, provider);
          public object? GetService(Type serviceType) => null;
          public IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();
        }

        public sealed class ItemComparerImpl : IItemComparer {
          public int Compare(object? x, object? y) => 0;
          public int Compare(IReadOnlyItem? x, IReadOnlyItem? y) => (x?.Id ?? 0).CompareTo(y?.Id ?? 0);
          public new bool Equals(object? x, object? y) => false;
          public int GetHashCode(object obj) => obj.GetHashCode();
          public bool Equals(IReadOnlyItem? x, IReadOnlyItem? y) => x?.Id == y?.Id;
          public int GetHashCode([DisallowNull] IReadOnlyItem obj) => obj.Id.GetHashCode();
        }

        public static class IntrinsicConsumer {
          public static bool Verify(ItemImpl a, ItemImpl b, ItemComparerImpl cmp) {
            IReadOnlyItem ra = a;
            IItem ma = a;
            IReadOnlyItemComparer rcmp = cmp;
            IItemComparer mcmp = cmp;
            _ = ra.GetService(typeof(int));
            _ = ra.GetEnumerator();
            _ = ra.ToString(null, null);
            Span<char> cbuf = stackalloc char[16];
            Span<byte> bbuf = stackalloc byte[16];
            _ = ra.TryFormat(cbuf, out _, default, null);
            _ = ra.TryFormat(bbuf, out _, default, null);
            return ((IComparable) ra).CompareTo(b) == 0 &&
                   ra.CompareTo(b) == 0 &&
                   ma.CompareTo(ma) == 0 &&
                   ra.Equals(b) &&
                   ma.Equals(ma) &&
                   rcmp.Compare(ra, b) == 0 &&
                   mcmp.Compare(ma, b) == 0 &&
                   rcmp.Equals(ra, b) &&
                   mcmp.Equals(ma, b) &&
                   rcmp.GetHashCode(ra) == mcmp.GetHashCode(ma);
          }
        }
        """);
  }

  [Test]
  public void TestIntrinsicReadOnlyCollectionAndAsyncEnumerableInterfacesCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Threading;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IKey {
          string Name { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IRoListHost : IReadOnlyList<IVal> {
          void Clear();
        }

        [GenerateReadOnly]
        public partial interface IRoSetHost : IReadOnlySet<IVal> {
          void Clear();
        }

        [GenerateReadOnly]
        public partial interface IRoDictHost : IReadOnlyDictionary<IKey, IVal> {
          void Clear();
        }

        [GenerateReadOnly]
        public partial interface IAsyncHost : IAsyncEnumerable<IVal>, IReadOnlyList<int> {
          void Reset();
        }

        public sealed class ListImpl : IRoListHost {
          private readonly List<IVal> list_ = [];
          public int Count => this.list_.Count;
          public IVal this[int index] => this.list_[index];
          public void Clear() {}
          public IEnumerator<IVal> GetEnumerator() => this.list_.GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        public sealed class SetImpl : IRoSetHost {
          private readonly HashSet<IVal> set_ = [];
          public int Count => this.set_.Count;
          public void Clear() {}
          public bool Contains(IVal item) => this.set_.Contains(item);
          public bool IsProperSubsetOf(IEnumerable<IVal> other) => this.set_.IsProperSubsetOf(other);
          public bool IsProperSupersetOf(IEnumerable<IVal> other) => this.set_.IsProperSupersetOf(other);
          public bool IsSubsetOf(IEnumerable<IVal> other) => this.set_.IsSubsetOf(other);
          public bool IsSupersetOf(IEnumerable<IVal> other) => this.set_.IsSupersetOf(other);
          public bool Overlaps(IEnumerable<IVal> other) => this.set_.Overlaps(other);
          public bool SetEquals(IEnumerable<IVal> other) => this.set_.SetEquals(other);
          public IEnumerator<IVal> GetEnumerator() => this.set_.GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        public sealed class DictImpl : IRoDictHost {
          private readonly Dictionary<IKey, IVal> dict_ = [];
          public int Count => this.dict_.Count;
          public IEnumerable<IKey> Keys => this.dict_.Keys;
          public IEnumerable<IVal> Values => this.dict_.Values;
          public IVal this[IKey key] => this.dict_[key];
          public void Clear() {}
          public bool ContainsKey(IKey key) => this.dict_.ContainsKey(key);
          public bool TryGetValue(IKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out IVal value)
            => this.dict_.TryGetValue(key, out value);
          public IEnumerator<KeyValuePair<IKey, IVal>> GetEnumerator() => this.dict_.GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        public sealed class AsyncImpl : IAsyncHost {
          public int Count => 0;
          public int this[int index] => 0;
          public void Reset() {}
          public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>) Array.Empty<int>()).GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
          public IAsyncEnumerator<IVal> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        }

        public static class CollectionConsumer {
          public static void Verify(ListImpl list, SetImpl set, DictImpl dict, AsyncImpl asyncHost, IReadOnlyKey k, IReadOnlyVal v) {
            IReadOnlyRoListHost roList = list;
            _ = roList.Count;
            _ = roList[0];
            IReadOnlyRoSetHost roSet = set;
            _ = roSet.Count;
            _ = roSet.Contains(v);
            IReadOnlyRoDictHost roDict = dict;
            _ = roDict.Count;
            _ = roDict[k];
            _ = roDict.Keys;
            _ = roDict.Values;
            _ = roDict.ContainsKey(k);
            _ = roDict.TryGetValue(k, out _);
            IReadOnlyAsyncHost roAsync = asyncHost;
            _ = roAsync.Count;
            _ = roAsync[0];
            _ = roAsync.GetAsyncEnumerator();
          }
        }
        """);
  }

  [Test]
  public void TestReadOnlyDictionaryIndexerThrowsKeyNotFoundForForeignKey() {
    const string src = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Diagnostics.CodeAnalysis;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IKey {
          string Name { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IRoDictHost : IReadOnlyDictionary<IKey, IVal> {
          void Clear();
        }

        public sealed class ForeignReadOnlyKey(string name) : IReadOnlyKey {
          public string Name { get; } = name;
        }

        public sealed class KeyImpl(string name) : IKey {
          public string Name { get; set; } = name;
        }

        public sealed class ValImpl(int x) : IVal {
          public int X { get; set; } = x;
        }

        public sealed class DictImpl : IRoDictHost {
          private readonly Dictionary<IKey, IVal> dict_ = [];
          public void Add(IKey k, IVal v) => this.dict_[k] = v;
          public int Count => this.dict_.Count;
          public IEnumerable<IKey> Keys => this.dict_.Keys;
          public IEnumerable<IVal> Values => this.dict_.Values;
          public IVal this[IKey key] => this.dict_[key];
          public void Clear() {}
          public bool ContainsKey(IKey key) => this.dict_.ContainsKey(key);
          public bool TryGetValue(IKey key, [MaybeNullWhen(false)] out IVal value)
            => this.dict_.TryGetValue(key, out value);
          public IEnumerator<KeyValuePair<IKey, IVal>> GetEnumerator() => this.dict_.GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        public static class DictRunner {
          public static bool Verify() {
            var dict = new DictImpl();
            var k = new KeyImpl("a");
            dict.Add(k, new ValImpl(42));
            IReadOnlyRoDictHost ro = dict;
            if (ro[k].X != 42 || ro.ContainsKey(new ForeignReadOnlyKey("a")) ||
                ro.TryGetValue(new ForeignReadOnlyKey("a"), out _)) {
              return false;
            }
            try {
              _ = ro[new ForeignReadOnlyKey("a")];
              return false;
            } catch (KeyNotFoundException) {
              return true;
            }
          }
        }
        """;

    var result = ReadOnlyGeneratorTestUtil.CompileAndInvokeWithGenerated<bool>(
        src,
        "foo.bar.DictRunner",
        "Verify");
    Assert.IsTrue(result);
  }

  [Test]
  public void TestReadOnlySetBridgeContainsNullWhenSetContainsNull() {
    const string src = """
        using System.Collections;
        using System.Collections.Generic;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IVal {
          int X { get; set; }
        }

        [GenerateReadOnly]
        public partial interface INullableSetHost : IReadOnlySet<IVal?> {
          void Clear();
        }

        public sealed class NullableSetImpl : INullableSetHost {
          private readonly HashSet<IVal?> set_ = [null];
          public int Count => this.set_.Count;
          public void Clear() {}
          public bool Contains(IVal? item) => this.set_.Contains(item);
          public bool IsProperSubsetOf(IEnumerable<IVal?> other) => this.set_.IsProperSubsetOf(other);
          public bool IsProperSupersetOf(IEnumerable<IVal?> other) => this.set_.IsProperSupersetOf(other);
          public bool IsSubsetOf(IEnumerable<IVal?> other) => this.set_.IsSubsetOf(other);
          public bool IsSupersetOf(IEnumerable<IVal?> other) => this.set_.IsSupersetOf(other);
          public bool Overlaps(IEnumerable<IVal?> other) => this.set_.Overlaps(other);
          public bool SetEquals(IEnumerable<IVal?> other) => this.set_.SetEquals(other);
          public IEnumerator<IVal?> GetEnumerator() => this.set_.GetEnumerator();
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }

        public sealed class ForeignReadOnlyVal : IReadOnlyVal {
          public int X => 0;
        }

        public static class SetRunner {
          public static bool Verify() {
            IReadOnlyNullableSetHost ro = new NullableSetImpl();
            return ro.Contains(null) && !ro.Contains(new ForeignReadOnlyVal());
          }
        }
        """;

    var result = ReadOnlyGeneratorTestUtil.CompileAndInvokeWithGenerated<bool>(
        src,
        "foo.bar.SetRunner",
        "Verify");
    Assert.IsTrue(result);
  }
}
