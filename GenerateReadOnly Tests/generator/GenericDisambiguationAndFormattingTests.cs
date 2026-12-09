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
}
