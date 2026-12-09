using NUnit.Framework;


namespace readOnly.generator;

internal class ComplexInheritanceTests {
  [Test]
  public void TestGeneratesOverlappingPropertiesAsExpected() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface ITopType<TSelf> where TSelf : ITopType<TSelf> {
          TSelf Data { get; set; }
        }

        [GenerateReadOnly]
        public partial interface ITopType : ITopType<ITopType>;

        [GenerateReadOnly]
        public partial interface IChildType : ITopType, ITopType<IChildType>;

        public partial class ChildTypeImpl : IChildType {
          public IChildType Data { get; set; }
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType<TSelf> : IReadOnlyTopType<TSelf> {
          TSelf IReadOnlyTopType<TSelf>.Data => Data;
        }

        public partial interface IReadOnlyTopType<out TSelf> where TSelf : IReadOnlyTopType<TSelf> {
          public TSelf Data { get; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType : IReadOnlyTopType {
          public new ITopType Data { get; set; }
          IReadOnlyTopType IReadOnlyTopType<IReadOnlyTopType>.Data => Data;
          ITopType ITopType<ITopType>.Data {
            get => Data;
            set => Data = value;
          }
        }

        public partial interface IReadOnlyTopType : IReadOnlyTopType<IReadOnlyTopType>;

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IChildType : IReadOnlyChildType {
          public new IChildType Data { get; set; }
          IReadOnlyChildType IReadOnlyChildType.Data => Data;
          IReadOnlyChildType IReadOnlyTopType<IReadOnlyChildType>.Data => Data;
          IReadOnlyTopType IReadOnlyTopType<IReadOnlyTopType>.Data => Data;
          ITopType ITopType.Data {
            get => Data;
            set => Data = (IChildType) value;
          }
          IChildType ITopType<IChildType>.Data {
            get => Data;
            set => Data = value;
          }
          ITopType ITopType<ITopType>.Data {
            get => Data;
            set => Data = (IChildType) value;
          }
        }

        public partial interface IReadOnlyChildType : IReadOnlyTopType, IReadOnlyTopType<IReadOnlyChildType> {
          public new IReadOnlyChildType Data { get; }
        }

        """);
  }

  [Test]
  public void TestGeneratesOverlappingMethodsAsExpected() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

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
          public IChildType Foo(IChildType a);
          public int Bar() => 0;
          public void Abc(int a) {}
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType<TSelf> : IReadOnlyTopType<TSelf>;

        public partial interface IReadOnlyTopType<out TSelf> where TSelf : IReadOnlyTopType<TSelf>;

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType : IReadOnlyTopType;

        public partial interface IReadOnlyTopType : IReadOnlyTopType<IReadOnlyTopType>;

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IChildType : IReadOnlyChildType {
          public new void Abc(int a);
          public new int Bar();
          public new IChildType Foo(IChildType a);
          void ITopType<IChildType>.Abc(int a) => Abc(a);
          void ITopType<ITopType>.Abc(int a) => Abc(a);
          int ITopType<IChildType>.Bar() => Bar();
          int ITopType<ITopType>.Bar() => Bar();
          IChildType ITopType<IChildType>.Foo(IChildType a) => Foo(a);
          ITopType ITopType<ITopType>.Foo(ITopType a) => Foo((IChildType) a);
        }

        public partial interface IReadOnlyChildType : IReadOnlyTopType, IReadOnlyTopType<IReadOnlyChildType>;

        """);
  }

  [Test]
  public void TestGeneratesOverlappingConstMethodsAsExpected() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface ITopType<TSelf> where TSelf : ITopType<TSelf> {
          [Const]
          TSelf Foo(TSelf a);
          [Const]
          int Bar();
          [Const]
          void Abc(int a);
        }

        [GenerateReadOnly]
        public partial interface ITopType : ITopType<ITopType>;

        [GenerateReadOnly]
        public partial interface IChildType : ITopType, ITopType<IChildType>;
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType<TSelf> : IReadOnlyTopType<TSelf> {
          void IReadOnlyTopType<TSelf>.Abc(int a) => Abc(a);
          int IReadOnlyTopType<TSelf>.Bar() => Bar();
          TSelf IReadOnlyTopType<TSelf>.Foo(TSelf a) => Foo(a);
        }

        public partial interface IReadOnlyTopType<TSelf> where TSelf : IReadOnlyTopType<TSelf> {
          public void Abc(int a);
          public int Bar();
          public TSelf Foo(TSelf a);
        }

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface ITopType : IReadOnlyTopType {
          public new void Abc(int a);
          public new int Bar();
          public new ITopType Foo(ITopType a);
          void IReadOnlyTopType<IReadOnlyTopType>.Abc(int a) => Abc(a);
          void ITopType<ITopType>.Abc(int a) => Abc(a);
          int IReadOnlyTopType<IReadOnlyTopType>.Bar() => Bar();
          int ITopType<ITopType>.Bar() => Bar();
          IReadOnlyTopType IReadOnlyTopType<IReadOnlyTopType>.Foo(IReadOnlyTopType a) => Foo((ITopType) a);
          ITopType ITopType<ITopType>.Foo(ITopType a) => Foo(a);
        }

        public partial interface IReadOnlyTopType : IReadOnlyTopType<IReadOnlyTopType>;

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IChildType : IReadOnlyChildType {
          public new void Abc(int a);
          public new int Bar();
          public new IChildType Foo(IChildType a);
          void IReadOnlyChildType.Abc(int a) => Abc(a);
          void IReadOnlyTopType<IReadOnlyChildType>.Abc(int a) => Abc(a);
          void IReadOnlyTopType<IReadOnlyTopType>.Abc(int a) => Abc(a);
          void ITopType.Abc(int a) => Abc(a);
          void ITopType<IChildType>.Abc(int a) => Abc(a);
          void ITopType<ITopType>.Abc(int a) => Abc(a);
          int IReadOnlyChildType.Bar() => Bar();
          int IReadOnlyTopType<IReadOnlyChildType>.Bar() => Bar();
          int IReadOnlyTopType<IReadOnlyTopType>.Bar() => Bar();
          int ITopType.Bar() => Bar();
          int ITopType<IChildType>.Bar() => Bar();
          int ITopType<ITopType>.Bar() => Bar();
          IReadOnlyChildType IReadOnlyTopType<IReadOnlyChildType>.Foo(IReadOnlyChildType a) => Foo((IChildType) a);
          IReadOnlyTopType IReadOnlyTopType<IReadOnlyTopType>.Foo(IReadOnlyTopType a) => Foo((IChildType) a);
          ITopType ITopType.Foo(ITopType a) => Foo((IChildType) a);
          IChildType ITopType<IChildType>.Foo(IChildType a) => Foo(a);
          ITopType ITopType<ITopType>.Foo(ITopType a) => Foo((IChildType) a);
        }

        public partial interface IReadOnlyChildType : IReadOnlyTopType, IReadOnlyTopType<IReadOnlyChildType> {
          public new void Abc(int a);
          public new int Bar();
        }

        """);
  }

  [Test]
  public void TestGeneratesDisambiguatorsAcrossUnrelatedInterfaces() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IA {
          [Const]
          int Bar();
          int Value { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IB {
          [Const]
          int Bar();
          int Value { get; set; }
        }

        [GenerateReadOnly]
        public partial interface IC : IA, IB;
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IA : IReadOnlyA {
          int IReadOnlyA.Bar() => Bar();
          int IReadOnlyA.Value => Value;
        }

        public partial interface IReadOnlyA {
          public int Bar();
          public int Value { get; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IB : IReadOnlyB {
          int IReadOnlyB.Bar() => Bar();
          int IReadOnlyB.Value => Value;
        }

        public partial interface IReadOnlyB {
          public int Bar();
          public int Value { get; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IC : IReadOnlyC {
          public new int Bar();
          public new int Value { get; set; }
          int IA.Bar() => Bar();
          int IB.Bar() => Bar();
          int IReadOnlyA.Bar() => Bar();
          int IReadOnlyB.Bar() => Bar();
          int IReadOnlyC.Bar() => Bar();
          int IA.Value {
            get => Value;
            set => Value = value;
          }
          int IB.Value {
            get => Value;
            set => Value = value;
          }
          int IReadOnlyA.Value => Value;
          int IReadOnlyB.Value => Value;
          int IReadOnlyC.Value => Value;
        }

        public partial interface IReadOnlyC : IReadOnlyA, IReadOnlyB {
          public new int Bar();
          public new int Value { get; }
        }

        """);
  }
}
