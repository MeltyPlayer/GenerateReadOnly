using NUnit.Framework;

using readOnly;


namespace build.complexInheritanceProperties;

[GenerateReadOnly]
public partial interface ITopType<TSelf> where TSelf : ITopType<TSelf> {
  TSelf Data { get; set; }
}

[GenerateReadOnly]
public partial interface ITopType : ITopType<ITopType>;

[GenerateReadOnly]
public partial interface IChildType : ITopType, ITopType<IChildType>;

public partial class ChildTypeImpl : IChildType {
  public IChildType Data { get; set; } = null!;
}

public class ComplexInheritancePropertiesTests {
  [Test]
  public void TestDisambiguatedPropertiesCompileAndDispatch() {
    var child = new ChildTypeImpl();
    child.Data = child;

    IChildType asChild = child;
    ITopType asTop = child;
    IReadOnlyChildType asReadOnlyChild = child;
    IReadOnlyTopType asReadOnlyTop = child;

    Assert.AreSame(child, asChild.Data);
    Assert.AreSame(child, asTop.Data);
    Assert.AreSame(child, asReadOnlyChild.Data);
    Assert.AreSame(child, asReadOnlyTop.Data);

    var next = new ChildTypeImpl();
    asTop.Data = next;
    Assert.AreSame(next, child.Data);
  }
}