using NUnit.Framework;


namespace readOnly.generator;

internal class DefaultValueTests {
  [Test]
  [TestCase("null")]
  [TestCase("false")]
  [TestCase("true")]
  public void TestSupportsDefaultBools(string boolValue) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;
          
          namespace foo.bar;
          
          [GenerateReadOnly]
          public partial interface IWrapper {
            [Const]
            public void Foo(bool? value = {{boolValue}});
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;
          
          public partial interface IWrapper : IReadOnlyWrapper {
            void IReadOnlyWrapper.Foo(bool? value) => Foo(value);
          }
          
          public partial interface IReadOnlyWrapper {
            public void Foo(bool? value = {{boolValue}});
          }

          """);
  }

  [Test]
  [TestCase("null")]
  [TestCase("0")]
  [TestCase("-123")]
  [TestCase("123")]
  public void TestSupportsDefaultInts(string intValue) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;
          
          namespace foo.bar;
          
          [GenerateReadOnly]
          public partial interface IWrapper {
            [Const]
            public void Foo(int? value = {{intValue}});
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;
          
          public partial interface IWrapper : IReadOnlyWrapper {
            void IReadOnlyWrapper.Foo(int? value) => Foo(value);
          }
          
          public partial interface IReadOnlyWrapper {
            public void Foo(int? value = {{intValue}});
          }

          """);
  }

  [Test]
  [TestCase("null", "null")]
  [TestCase("SomeType.FOO", "(other.SomeType) 123")]
  public void
      TestSupportsDefaultEnums(string enumValue, string readonlyValue) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;
          using foo.bar.other;

          namespace foo.bar.other {
            public enum SomeType {
              FOO = 123,
            }
          }

          namespace foo.bar {
            [GenerateReadOnly]
            public partial interface IWrapper {
              [Const]
              public void Foo(SomeType? value = {{enumValue}});
            }
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;
          
          public partial interface IWrapper : IReadOnlyWrapper {
            void IReadOnlyWrapper.Foo(other.SomeType? value) => Foo(value);
          }
          
          public partial interface IReadOnlyWrapper {
            public void Foo(other.SomeType? value = {{readonlyValue}});
          }

          """);
  }

  [Test]
  public void TestEscapesStringsAndCharsAndHandlesStructDefaults() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """"
        using readOnly;
        using System.Threading;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IWrapper {
          [Const]
          void Foo(
              string s = "a\"b\nc\\d\t",
              char c = '\'',
              char backslash = '\\',
              float f = 1.5f,
              float nan = float.NaN,
              double d = double.PositiveInfinity,
              decimal m = 2.25m,
              CancellationToken ct = default);
        }
        """",
        """
        #nullable enable

        namespace foo.bar;

        public partial interface IWrapper : IReadOnlyWrapper {
          void IReadOnlyWrapper.Foo(string s, char c, char backslash, float f, float nan, double d, System.Decimal m, System.Threading.CancellationToken ct) => Foo(s, c, backslash, f, nan, d, m, ct);
        }

        public partial interface IReadOnlyWrapper {
          public void Foo(string s = "a\"b\nc\\d\t", char c = '\'', char backslash = '\\', float f = 1.5f, float nan = float.NaN, double d = double.PositiveInfinity, System.Decimal m = 2.25m, System.Threading.CancellationToken ct = default);
        }

        """);
  }
}