using NUnit.Framework;

using readOnly;

namespace build;

[GenerateReadOnly]
public partial class Badge {
  public string Label { get; set; } = "";
}

[GenerateReadOnly]
public partial record RecordPerson(string Name, Badge Badge);

[GenerateReadOnly]
public partial record RecordEmployee(string Name, Badge Badge, int Level)
    : RecordPerson(Name, Badge);

[GenerateReadOnly]
public partial record struct RecordPoint(int X, int Y);

public partial class GenericOuter<T> {
  [GenerateReadOnly]
  public partial class NestedInner {
    public T Value { get; set; } = default!;
  }
}

public class RecordAndNestedCompileTests {
  [Test]
  public void TestRecordRecordStructAndNestedGenericWorkAtRuntime() {
    var badge = new Badge { Label = "Gold" };
    var emp = new RecordEmployee("Alice", badge, 5);
    IReadOnlyRecordEmployee roEmp = emp;
    IReadOnlyRecordPerson roPerson = roEmp;

    Assert.AreEqual("Alice", roPerson.Name);
    Assert.AreEqual("Gold", roEmp.Badge.Label);
    Assert.AreEqual(5, roEmp.Level);

    var pt = new RecordPoint(3, 4);
    IReadOnlyRecordPoint roPt = pt;
    Assert.AreEqual(3, roPt.X);
    Assert.AreEqual(4, roPt.Y);

    var inner = new GenericOuter<string>.NestedInner { Value = "hello" };
    GenericOuter<string>.IReadOnlyNestedInner roInner = inner;
    Assert.AreEqual("hello", roInner.Value);
  }
}
