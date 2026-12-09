using NUnit.Framework;

using readOnly;


namespace build.complexInheritanceMethods;

[GenerateReadOnly]
public partial interface ITopType<TSelf> where TSelf : ITopType<TSelf> {
  TSelf Foo(TSelf a);
  int Bar();
  void Abc(int a);
}

[GenerateReadOnly]
public partial interface ITopType : ITopType<ITopType>;

[GenerateReadOnly]
public partial interface IChildType : ITopType, ITopType<IChildType>;

public partial class ChildTypeImpl : IChildType {
  public int LastAbc { get; private set; }

  public IChildType Foo(IChildType a) => a;

  public int Bar() => 42;

  public void Abc(int a) => this.LastAbc = a;
}

[GenerateReadOnly]
public partial interface IConstTopType<TSelf>
    where TSelf : IConstTopType<TSelf> {
  [Const]
  TSelf Foo(TSelf a);

  [Const]
  int Bar();

  [Const]
  void Abc(int a);
}

[GenerateReadOnly]
public partial interface IConstTopType : IConstTopType<IConstTopType>;

[GenerateReadOnly]
public partial interface IConstChildType
    : IConstTopType, IConstTopType<IConstChildType>;

public partial class ConstChildTypeImpl : IConstChildType {
  public int LastAbc { get; private set; }

  public IConstChildType Foo(IConstChildType a) => a;

  public int Bar() => 99;

  public void Abc(int a) => this.LastAbc = a;
}

public class ComplexInheritanceMethodsTests {
  [Test]
  public void TestDisambiguatedMutableMethodsCompileAndDispatch() {
    var child = new ChildTypeImpl();
    IChildType asChild = child;
    ITopType asTop = child;

    Assert.AreEqual(42, asChild.Bar());
    Assert.AreEqual(42, ((ITopType<IChildType>) child).Bar());
    Assert.AreEqual(42, ((ITopType<ITopType>) child).Bar());

    asChild.Abc(7);
    Assert.AreEqual(7, child.LastAbc);
    ((ITopType<ITopType>) child).Abc(11);
    Assert.AreEqual(11, child.LastAbc);

    Assert.AreSame(child, asChild.Foo(child));
    Assert.AreSame(child, ((ITopType<ITopType>) asTop).Foo(asTop));
  }

  [Test]
  public void TestDisambiguatedConstMethodsCompileAndDispatch() {
    var child = new ConstChildTypeImpl();
    IConstChildType asChild = child;
    IConstTopType asTop = child;
    IReadOnlyConstChildType asReadOnlyChild = child;
    IReadOnlyConstTopType asReadOnlyTop = child;

    Assert.AreEqual(99, asChild.Bar());
    Assert.AreEqual(99, asTop.Bar());
    Assert.AreEqual(99, asReadOnlyChild.Bar());
    Assert.AreEqual(99, asReadOnlyTop.Bar());

    asReadOnlyChild.Abc(123);
    Assert.AreEqual(123, child.LastAbc);
    asReadOnlyTop.Abc(456);
    Assert.AreEqual(456, child.LastAbc);

    Assert.AreSame(child, asChild.Foo(child));
    Assert.AreSame(child, asTop.Foo(asTop));
    Assert.AreSame(child, asReadOnlyChild.Foo(asReadOnlyChild));
    Assert.AreSame(child, asReadOnlyTop.Foo(asReadOnlyTop));
  }
}