using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

namespace readOnly.runtime;

internal class ReadOnlyAdaptersTests {
  private interface IReadOnlyKey;

  private sealed class Key(string label) : IReadOnlyKey {
    public override string ToString() => label;
  }

  [Test]
  public void TestConvertArrayAndSequenceAdapters() {
    var arr = ReadOnlyAdapters.ConvertArray([1, 2, 3], x => x * 10);
    CollectionAssert.AreEqual(new[] { 10, 20, 30 }, arr);

    var seq = ReadOnlyAdapters.WrapEnumerable([1, 2], x => x + 1);
    CollectionAssert.AreEqual(new[] { 2, 3 }, seq.ToArray());

    ICollection<int> colSource = new List<int> { 4, 5 };
    var col = ReadOnlyAdapters.WrapCollection(colSource, x => x.ToString());
    Assert.AreEqual(2, col.Count);
    CollectionAssert.AreEqual(new[] { "4", "5" }, col.ToArray());
    Assert.IsTrue(((IEnumerable) col).GetEnumerator().MoveNext());

    IReadOnlyCollection<int> roColSource = new List<int> { 6, 7, 8 };
    var roCol = ReadOnlyAdapters.WrapReadOnlyCollection(roColSource, x => x * 2);
    Assert.AreEqual(3, roCol.Count);
    CollectionAssert.AreEqual(new[] { 12, 14, 16 }, roCol.ToArray());

    IList<int> listSource = new List<int> { 9, 10 };
    var list = ReadOnlyAdapters.WrapList(listSource, x => x + 100);
    Assert.AreEqual(2, list.Count);
    Assert.AreEqual(109, list[0]);
    Assert.AreEqual(110, list[1]);
    CollectionAssert.AreEqual(new[] { 109, 110 }, list.ToArray());
    Assert.IsTrue(((IEnumerable) list).GetEnumerator().MoveNext());

    IReadOnlyList<int> roListSource = new List<int> { 11, 12 };
    var roList = ReadOnlyAdapters.WrapReadOnlyList(roListSource, x => x - 1);
    Assert.AreEqual(2, roList.Count);
    Assert.AreEqual(10, roList[0]);
    CollectionAssert.AreEqual(new[] { 10, 11 }, roList.ToArray());
  }

  [Test]
  public void TestSetAdapters() {
    var k1 = new Key("a");
    var k2 = new Key("b");
    var k3 = new Key("c");
    ISet<Key> setSource = new HashSet<Key> { k1, k2 };

    var wrapped = ReadOnlyAdapters.WrapSet<Key, IReadOnlyKey>(setSource, x => x);
    Assert.AreEqual(2, wrapped.Count);
    Assert.IsTrue(wrapped.Contains(k1));
    Assert.IsFalse(wrapped.Contains(k3));
    Assert.IsTrue(wrapped.IsSubsetOf([k1, k2, k3]));
    Assert.IsTrue(wrapped.IsProperSubsetOf([k1, k2, k3]));
    Assert.IsTrue(wrapped.IsSupersetOf([k1]));
    Assert.IsTrue(wrapped.IsProperSupersetOf([k1]));
    Assert.IsTrue(wrapped.Overlaps([k2, k3]));
    Assert.IsTrue(wrapped.SetEquals([k2, k1]));
    CollectionAssert.AreEquivalent(new IReadOnlyKey[] { k1, k2 }, wrapped.ToArray());
    Assert.IsTrue(((IEnumerable) wrapped).GetEnumerator().MoveNext());

    IReadOnlySet<Key> roSetSource = new HashSet<Key> { k1 };
    var wrappedRo = ReadOnlyAdapters.WrapReadOnlySet<Key, IReadOnlyKey>(
        roSetSource,
        x => x);
    Assert.AreEqual(1, wrappedRo.Count);
    Assert.IsTrue(wrappedRo.Contains(k1));
    Assert.IsFalse(wrappedRo.Contains(k2));
    Assert.IsFalse(wrappedRo.Contains(null!));

    ISet<Key?> nullableSet = new HashSet<Key?> { k1, null };
    var wrappedNullable = ReadOnlyAdapters.WrapSet<Key?, IReadOnlyKey?>(
        nullableSet,
        x => x);
    Assert.IsTrue(wrappedNullable.Contains(k1));
    Assert.IsTrue(wrappedNullable.Contains(null));

    ISet<int> valueSet = new HashSet<int> { 1 };
    var wrappedObjFromInt = ReadOnlyAdapters.WrapSet<int, object?>(valueSet, x => x);
    Assert.IsTrue(wrappedObjFromInt.Contains(1));
    Assert.IsFalse(wrappedObjFromInt.Contains(null));
  }

  [Test]
  public void TestDictionaryAndKeyedDictionaryAdapters() {
    IDictionary<string, int> dictSource = new Dictionary<string, int> {
        ["a"] = 1,
        ["b"] = 2,
    };
    var dict = ReadOnlyAdapters.WrapDictionary(dictSource, v => v * 10);
    Assert.AreEqual(2, dict.Count);
    Assert.IsTrue(dict.ContainsKey("a"));
    Assert.IsFalse(dict.ContainsKey("z"));
    Assert.AreEqual(10, dict["a"]);
    Assert.IsTrue(dict.TryGetValue("b", out var hit));
    Assert.AreEqual(20, hit);
    Assert.IsFalse(dict.TryGetValue("z", out var miss));
    Assert.AreEqual(0, miss);
    CollectionAssert.AreEquivalent(new[] { "a", "b" }, dict.Keys.ToArray());
    CollectionAssert.AreEquivalent(new[] { 10, 20 }, dict.Values.ToArray());
    CollectionAssert.AreEquivalent(
        new[] {
            new KeyValuePair<string, int>("a", 10),
            new KeyValuePair<string, int>("b", 20),
        },
        dict.ToArray());
    Assert.IsTrue(((IEnumerable) dict).GetEnumerator().MoveNext());

    IReadOnlyDictionary<string, int> roDictSource = new Dictionary<string, int> {
        ["x"] = 7,
    };
    var roDict = ReadOnlyAdapters.WrapReadOnlyDictionary(roDictSource, v => v + 1);
    Assert.AreEqual(1, roDict.Count);
    Assert.IsTrue(roDict.ContainsKey("x"));
    Assert.AreEqual(8, roDict["x"]);
    Assert.IsTrue(roDict.TryGetValue("x", out var roHit));
    Assert.AreEqual(8, roHit);
    Assert.IsFalse(roDict.TryGetValue("missing", out _));
    CollectionAssert.AreEqual(new[] { "x" }, roDict.Keys.ToArray());
    CollectionAssert.AreEqual(new[] { 8 }, roDict.Values.ToArray());
    Assert.IsTrue(((IEnumerable) roDict).GetEnumerator().MoveNext());

    var k1 = new Key("k1");
    var k2 = new Key("k2");
    IDictionary<Key, int> keyedSource = new Dictionary<Key, int> { [k1] = 5 };
    var keyed = ReadOnlyAdapters.WrapDictionaryWithKey<Key, int, IReadOnlyKey, string>(
        keyedSource,
        k => k,
        v => $"v{v}");
    Assert.AreEqual(1, keyed.Count);
    Assert.IsTrue(keyed.ContainsKey(k1));
    Assert.IsFalse(keyed.ContainsKey(k2));
    Assert.AreEqual("v5", keyed[k1]);
    Assert.Throws<KeyNotFoundException>(() => _ = keyed[k2]);
    Assert.IsTrue(keyed.TryGetValue(k1, out var kHit));
    Assert.AreEqual("v5", kHit);
    Assert.IsFalse(keyed.TryGetValue(k2, out var kMiss));
    Assert.IsNull(kMiss);
    CollectionAssert.AreEqual(new IReadOnlyKey[] { k1 }, keyed.Keys.ToArray());
    CollectionAssert.AreEqual(new[] { "v5" }, keyed.Values.ToArray());
    Assert.AreEqual("v5", keyed.Single().Value);
    Assert.IsTrue(((IEnumerable) keyed).GetEnumerator().MoveNext());

    IReadOnlyDictionary<Key, int> roKeyedSource = new Dictionary<Key, int> {
        [k2] = 9,
    };
    var roKeyed = ReadOnlyAdapters
        .WrapReadOnlyDictionaryWithKey<Key, int, IReadOnlyKey, string>(
            roKeyedSource,
            k => k,
            v => $"r{v}");
    Assert.AreEqual(1, roKeyed.Count);
    Assert.IsTrue(roKeyed.ContainsKey(k2));
    Assert.IsFalse(roKeyed.ContainsKey(k1));
    Assert.AreEqual("r9", roKeyed[k2]);
    Assert.Throws<KeyNotFoundException>(() => _ = roKeyed[k1]);
    Assert.IsTrue(roKeyed.TryGetValue(k2, out var rkHit));
    Assert.AreEqual("r9", rkHit);
    Assert.IsFalse(roKeyed.TryGetValue(k1, out _));
    CollectionAssert.AreEqual(new IReadOnlyKey[] { k2 }, roKeyed.Keys.ToArray());
    CollectionAssert.AreEqual(new[] { "r9" }, roKeyed.Values.ToArray());
    Assert.AreEqual("r9", roKeyed.Single().Value);
    Assert.IsTrue(((IEnumerable) roKeyed).GetEnumerator().MoveNext());
  }

  [Test]
  public async Task TestWrapAsyncEnumerableAdapter() {
    static async IAsyncEnumerable<int> SourceAsync() {
      await Task.Yield();
      yield return 1;
      yield return 2;
      yield return 3;
    }

    var results = new List<string>();
    await foreach (var s in ReadOnlyAdapters.WrapAsyncEnumerable(SourceAsync(), x => $"v{x}")) {
      results.Add(s);
    }

    CollectionAssert.AreEqual(new[] { "v1", "v2", "v3" }, results);
  }
}

