using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using readOnly;


namespace build;

[GenerateReadOnly]
public partial struct RoStructItem {
  public int Id { get; set; }
}

[GenerateReadOnly]
public partial class AdapterHost {
  public Memory<int>? OptionalMemory { get; set; }

  public RoStructItem? OptionalStruct { get; set; }

  public (IValueType Item, int Count) Pair { get; set; }

  public (IValueType Item, Memory<int>? Mem) NestedTuple { get; set; }

  public IEnumerable<List<int>> NestedLists { get; set; } = [];

  public List<RoStructItem> StructList { get; set; } = [];

  public RoStructItem[] StructArray { get; set; } = [];

  public Dictionary<string, IValueType> ValueDict { get; set; } = new();

  public Dictionary<string, IValueType>? NullableDict { get; set; }

  public Dictionary<IValueType, int> KeyedDict { get; set; } = new();

  public List<Dictionary<string, IValueType>> NestedDictList { get; set; } = [];

  public HashSet<int> IntSet { get; set; } = [];

  public HashSet<IValueType> ValueSet { get; set; } = [];

  public int[,] Matrix { get; set; } = new int[2, 2];

  private int refTarget_ = 7;
  [Const]
  public ref int GetRef() => ref this.refTarget_;

  public int this[params int[] indices] => indices.Length;

  [Const]
  public (IValueType, int) MakePair(IValueType item, int count) => (item, count);
}

public class AdapterCastTests {
  [Test]
  public void TestNullableMemoryAndStructAdapters() {
    var host = new AdapterHost();
    IReadOnlyAdapterHost ro = host;

    Assert.IsNull(ro.OptionalMemory);
    Assert.IsNull(ro.OptionalStruct);

    var arr = new[] { 10, 20 };
    host.OptionalMemory = arr.AsMemory();
    host.OptionalStruct = new RoStructItem { Id = 77 };

    Assert.IsNotNull(ro.OptionalMemory);
    Assert.AreEqual(20, ro.OptionalMemory!.Value.Span[1]);
    Assert.IsNotNull(ro.OptionalStruct);
    Assert.AreEqual(77, ro.OptionalStruct!.Id);
  }

  [Test]
  public void TestTupleAdapters() {
    var val = new ValueType { Value = "hello" };
    var mem = new[] { 5, 6 }.AsMemory();
    var host = new AdapterHost {
        Pair = (val, 3),
        NestedTuple = (val, mem),
    };
    IReadOnlyAdapterHost ro = host;

    Assert.AreSame(val, ro.Pair.Item);
    Assert.AreEqual(3, ro.Pair.Count);

    Assert.AreSame(val, ro.NestedTuple.Item);
    Assert.AreEqual(6, ro.NestedTuple.Mem!.Value.Span[1]);

    var made = ro.MakePair(val, 9);
    Assert.AreSame(val, made.Item1);
    Assert.AreEqual(9, made.Item2);
  }

  [Test]
  public void TestNestedGenericCovariantCast() {
    var inner = new List<int> { 1, 2, 3 };
    var host = new AdapterHost {
        NestedLists = [inner],
    };
    IReadOnlyAdapterHost ro = host;

    var result = ro.NestedLists.Single();
    Assert.AreSame(inner, result);
    Assert.AreEqual(3, result.Count);
  }

  [Test]
  public void TestStructListAndArrayAdapters() {
    var host = new AdapterHost {
        StructList = [new RoStructItem { Id = 1 }, new RoStructItem { Id = 2 }],
        StructArray = [new RoStructItem { Id = 10 }],
    };
    IReadOnlyAdapterHost ro = host;

    Assert.AreEqual(2, ro.StructList.Count);
    Assert.AreEqual(1, ro.StructList[0].Id);
    Assert.AreEqual(2, ro.StructList[1].Id);

    Assert.AreEqual(1, ro.StructArray.Length);
    Assert.AreEqual(10, ro.StructArray[0].Id);
  }

  [Test]
  public void TestDictionaryAndNestedDictionaryAdapters() {
    var v1 = new ValueType { Value = "one" };
    var v2 = new ValueType { Value = "two" };
    var host = new AdapterHost {
        ValueDict = new Dictionary<string, IValueType> { ["a"] = v1 },
        NullableDict = null,
        KeyedDict = new Dictionary<IValueType, int> { [v2] = 42 },
        NestedDictList = [new Dictionary<string, IValueType> { ["b"] = v2 }],
    };
    IReadOnlyAdapterHost ro = host;

    Assert.AreEqual(1, ro.ValueDict.Count);
    Assert.IsTrue(ro.ValueDict.ContainsKey("a"));
    Assert.IsTrue(ro.ValueDict.TryGetValue("a", out var gotV1));
    Assert.AreSame(v1, gotV1);
    Assert.AreSame(v1, ro.ValueDict["a"]);
    Assert.AreEqual(new[] { "a" }, ro.ValueDict.Keys.ToArray());
    Assert.AreSame(v1, ro.ValueDict.Values.Single());

    Assert.IsNull(ro.NullableDict);
    host.NullableDict = new Dictionary<string, IValueType> { ["x"] = v1 };
    Assert.AreSame(v1, ro.NullableDict!["x"]);

    Assert.IsTrue(ro.KeyedDict.TryGetValue(v2, out var intVal));
    Assert.AreEqual(42, intVal);

    Assert.AreSame(v2, ro.NestedDictList[0]["b"]);
  }

  [Test]
  public void TestSetsMatrixParamsIndexerAndRefReadOnlyCompileAndRun() {
    var val = new ValueType { Value = "set-item" };
    var host = new AdapterHost {
        IntSet = [1, 2],
        ValueSet = [val],
        Matrix = new[,] { { 3, 4 }, { 5, 6 } },
    };
    IReadOnlyAdapterHost ro = host;

    Assert.IsTrue(ro.IntSet.Contains(2));
    Assert.IsTrue(ro.ValueSet.Contains(val));
    Assert.AreEqual(5, ro.Matrix[1, 0]);
    Assert.AreEqual(7, ro.GetRef());
    Assert.AreEqual(3, ro[10, 20, 30]);
  }
}

