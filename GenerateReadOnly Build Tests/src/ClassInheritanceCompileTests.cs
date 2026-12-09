using NUnit.Framework;

using readOnly;

namespace build;

[GenerateReadOnly]
public partial class BaseClassRo {
  public virtual int VirtualValue { get; set; } = 1;
  public int HiddenValue { get; set; } = 2;

  [Const]
  public virtual string Describe() => "base";

  [Const]
  public string HiddenMethod() => "base-method";
}

public class PlainMiddleClass : BaseClassRo {
  public int MiddleValue => 99;
}

[GenerateReadOnly]
public partial class DerivedClassRo : PlainMiddleClass {
  public override int VirtualValue { get; set; } = 10;
  public new string HiddenValue { get; set; } = "derived";

  [Const]
  public override string Describe() => "derived";

  [Const]
  public new int HiddenMethod() => 42;
}

[GenerateReadOnly]
public partial class DirectDerivedClassRo : BaseClassRo {
  public override int VirtualValue { get; set; } = 20;
  public new string HiddenValue { get; set; } = "direct-derived";

  [Const]
  public override string Describe() => "direct-derived";

  [Const]
  public new int HiddenMethod() => 84;
}

public class ClassInheritanceCompileTests {
  [Test]
  public void TestClassInheritanceOverrideAndNewDispatch() {
    var derived = new DerivedClassRo();
    IReadOnlyDerivedClassRo roDerived = derived;
    IReadOnlyBaseClassRo roBase = roDerived;

    Assert.AreEqual(10, roDerived.VirtualValue);
    Assert.AreEqual(10, roBase.VirtualValue);
    Assert.AreEqual("derived", roDerived.Describe());
    Assert.AreEqual("derived", roBase.Describe());
    Assert.AreEqual(99, derived.MiddleValue);

    Assert.AreEqual("derived", roDerived.HiddenValue);
    Assert.AreEqual(2, roBase.HiddenValue);
    Assert.AreEqual(42, roDerived.HiddenMethod());
    Assert.AreEqual("base-method", roBase.HiddenMethod());

    var directDerived = new DirectDerivedClassRo();
    IReadOnlyDirectDerivedClassRo roDirect = directDerived;
    IReadOnlyBaseClassRo roDirectBase = roDirect;

    Assert.AreEqual(20, roDirect.VirtualValue);
    Assert.AreEqual(20, roDirectBase.VirtualValue);
    Assert.AreEqual("direct-derived", roDirect.Describe());
    Assert.AreEqual("direct-derived", roDirectBase.Describe());
    Assert.AreEqual("direct-derived", roDirect.HiddenValue);
    Assert.AreEqual(2, roDirectBase.HiddenValue);
    Assert.AreEqual(84, roDirect.HiddenMethod());
    Assert.AreEqual("base-method", roDirectBase.HiddenMethod());
  }
}
