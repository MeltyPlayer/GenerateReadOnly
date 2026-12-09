using NUnit.Framework;


namespace readOnly.generator;

internal class MemberTests {
  [Test]
  [TestCase("bool")]
  [TestCase("byte")]
  [TestCase("sbyte")]
  [TestCase("short")]
  [TestCase("ushort")]
  [TestCase("int")]
  [TestCase("uint")]
  [TestCase("long")]
  [TestCase("ulong")]
  [TestCase("float")]
  [TestCase("double")]
  [TestCase("char")]
  public void TestPrimitive(string primitiveType) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;
          
          namespace foo.bar;
          
          [GenerateReadOnly]
          public partial interface IWrapper {
            public {{primitiveType}} Value { get; set; }
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;
          
          public partial interface IWrapper : IReadOnlyWrapper {
            {{primitiveType}} IReadOnlyWrapper.Value => Value;
          }
          
          public partial interface IReadOnlyWrapper {
            public {{primitiveType}} Value { get; }
          }

          """);
  }

  [Test]
  public void TestGeneric() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public IEnumerable<bool> Value { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          System.Collections.Generic.IEnumerable<bool> IReadOnlyWrapper.Value => Value;
        }
        
        public partial interface IReadOnlyWrapper {
          public System.Collections.Generic.IEnumerable<bool> Value { get; }
        }

        """);
  }

  [Test]
  public void TestNestedGeneric() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public IEnumerable<IEnumerable<bool>> Value { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          System.Collections.Generic.IEnumerable<System.Collections.Generic.IEnumerable<bool>> IReadOnlyWrapper.Value => Value;
        }
        
        public partial interface IReadOnlyWrapper {
          public System.Collections.Generic.IEnumerable<System.Collections.Generic.IEnumerable<bool>> Value { get; }
        }

        """);
  }

  [Test]
  public void TestIndexer() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public bool this[int index] { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          bool IReadOnlyWrapper.this[int index] => this[index];
        }
        
        public partial interface IReadOnlyWrapper {
          public bool this[int index] { get; }
        }

        """);
  }

  [Test]
  public void TestMultiIndexer() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public bool this[int x, int y] { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          bool IReadOnlyWrapper.this[int x, int y] => this[x, y];
        }
        
        public partial interface IReadOnlyWrapper {
          public bool this[int x, int y] { get; }
        }

        """);
  }

  [Test]
  [TestCase("ref")]
  [TestCase("out")]
  [TestCase("in")]
  public void TestSpecialParameterTypes(string paramType) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;
          using System.Collections.Generic;

          namespace foo.bar;
          
          [GenerateReadOnly]
          public partial interface IWrapper {
            [Const]
            public void Foo({{paramType}} int bar) {}
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;
          
          public partial interface IWrapper : IReadOnlyWrapper {
            void IReadOnlyWrapper.Foo({{paramType}} int bar) => Foo({{paramType}} bar);
          }
          
          public partial interface IReadOnlyWrapper {
            public void Foo({{paramType}} int bar);
          }

          """);
  }

  [Test]
  public void TestParams() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IWrapper {
          [Const]
          public void Foo(params int[] bar) {}
        }
        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          void IReadOnlyWrapper.Foo(params int[] bar) => Foo(bar);
        }
        
        public partial interface IReadOnlyWrapper {
          public void Foo(params int[] bar);
        }

        """);
  }

  [Test]
  public void TestNullableValues() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          [Const]
          public int? Foo(int? bar) {}
      
          public int? Bar { get; }
        }
        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          int? IReadOnlyWrapper.Bar => Bar;
          int? IReadOnlyWrapper.Foo(int? bar) => Foo(bar);
        }
        
        public partial interface IReadOnlyWrapper {
          public int? Bar { get; }
          public int? Foo(int? bar);
        }

        """);
  }

  [Test]
  public void TestOptionalValues() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          [Const]
          public int Foo(int a = 123, char b = '0', string c = "hello", int? d = null) {}
        }
        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          int IReadOnlyWrapper.Foo(int a, char b, string c, int? d) => Foo(a, b, c, d);
        }
        
        public partial interface IReadOnlyWrapper {
          public int Foo(int a = 123, char b = '0', string c = "hello", int? d = null);
        }

        """);
  }

  [Test]
  public void TestNamelessTuple() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public (bool, int) Tuple { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          (bool, int) IReadOnlyWrapper.Tuple => Tuple;
        }
        
        public partial interface IReadOnlyWrapper {
          public (bool, int) Tuple { get; }
        }

        """);
  }

  [Test]
  public void TestNamedTuple() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;
        using System.Collections.Generic;

        namespace foo.bar;
        
        [GenerateReadOnly]
        public partial interface IWrapper {
          public (bool a, int b) Tuple { get; set; }
        }

        """,
        """
        #nullable enable

        namespace foo.bar;
        
        public partial interface IWrapper : IReadOnlyWrapper {
          (bool a, int b) IReadOnlyWrapper.Tuple => Tuple;
        }
        
        public partial interface IReadOnlyWrapper {
          public (bool a, int b) Tuple { get; }
        }

        """);
  }

  [Test]
  public void TestMultiDimensionalArrayAndSpecialTypes() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IWrapper {
          int[,] Matrix { get; }
          decimal Money { get; }
          object Any { get; }
          nint Native { get; }
          nuint UNative { get; }
          dynamic Dyn { get; }
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IWrapper : IReadOnlyWrapper {
          object IReadOnlyWrapper.Any => Any;
          dynamic IReadOnlyWrapper.Dyn => Dyn;
          int[,] IReadOnlyWrapper.Matrix => Matrix;
          decimal IReadOnlyWrapper.Money => Money;
          nint IReadOnlyWrapper.Native => Native;
          nuint IReadOnlyWrapper.UNative => UNative;
        }

        public partial interface IReadOnlyWrapper {
          public object Any { get; }
          public dynamic Dyn { get; }
          public int[,] Matrix { get; }
          public decimal Money { get; }
          public nint Native { get; }
          public nuint UNative { get; }
        }

        """);
  }

  [Test]
  public void TestParamsIndexerAndRefReadOnlyReturn() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Wrapper {
          private int value_ = 5;
          public int this[params int[] indices] => indices.Length;
          [Const]
          public ref int GetRef() => ref this.value_;
          public ref readonly int RefProp => ref this.value_;
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial class Wrapper : IReadOnlyWrapper {
          ref readonly int IReadOnlyWrapper.GetRef() => ref GetRef();
          ref readonly int IReadOnlyWrapper.RefProp => ref RefProp;
          int IReadOnlyWrapper.this[params int[] indices] => this[indices];
        }

        public partial interface IReadOnlyWrapper {
          public ref readonly int GetRef();
          public ref readonly int RefProp { get; }
          public int this[params int[] indices] { get; }
        }

        """);
  }

  [Test]
  public void TestGenericDeclaringOuterTypeAndShadowedNamespace() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace other {
          public class Target;
        }

        namespace app.other {
          public partial class Outer<T> {
            public class Inner;
          }

          [GenerateReadOnly]
          public partial interface IWrapper {
            Outer<int>.Inner Nested { get; }
            global::other.Target Shadowed { get; }
          }
        }
        """,
        """
        #nullable enable

        namespace app.other;

        public partial interface IWrapper : IReadOnlyWrapper {
          Outer<int>.Inner IReadOnlyWrapper.Nested => Nested;
          global::other.Target IReadOnlyWrapper.Shadowed => Shadowed;
        }

        public partial interface IReadOnlyWrapper {
          public Outer<int>.Inner Nested { get; }
          public global::other.Target Shadowed { get; }
        }

        """);
  }
}