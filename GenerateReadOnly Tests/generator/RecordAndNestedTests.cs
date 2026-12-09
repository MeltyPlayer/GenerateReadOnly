using NUnit.Framework;

namespace readOnly.generator;

internal class RecordAndNestedTests {
  [Test]
  public void TestPositionalRecordInheritanceAndGenericRecordCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Item {
          public int Id { get; set; }
        }

        [GenerateReadOnly]
        public partial record Person(string Name, Item Favorite);

        [GenerateReadOnly]
        public partial record Employee(string Name, Item Favorite, string Role)
            : Person(Name, Favorite);

        [GenerateReadOnly]
        public partial record GenericBox<T>(T Value);

        public static class RecordConsumer {
          public static void Check(Employee emp, GenericBox<Item> box) {
            IReadOnlyPerson person = emp;
            IReadOnlyEmployee employee = emp;
            _ = person.Name;
            IReadOnlyItem fav = employee.Favorite;
            _ = fav.Id;
            _ = employee.Role;

            IReadOnlyGenericBox<IReadOnlyItem> roBox = box;
            _ = roBox.Value.Id;
          }
        }
        """);
  }

  [Test]
  public void TestPositionalRecordStructCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Tag {
          public string Text { get; set; } = "";
        }

        [GenerateReadOnly]
        public partial record struct LabeledPoint(int X, int Y, Tag Tag);

        public static class RecordStructConsumer {
          public static (int, int, string) Read(LabeledPoint point) {
            IReadOnlyLabeledPoint ro = point;
            return (ro.X, ro.Y, ro.Tag.Text);
          }
        }
        """);
  }

  [Test]
  public void TestNestedGenerateReadOnlyInsideGenericOuterTypeCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class Payload {
          public int Code { get; set; }
        }

        public partial class Outer<T> {
          [GenerateReadOnly]
          public partial class Inner {
            public T Value { get; set; } = default!;

            [Const]
            public T GetValue() => Value;
          }
        }

        [GenerateReadOnly]
        public partial class Holder {
          public Outer<int>.Inner IntInner { get; set; } = new();
          public Outer<Payload>.Inner PayloadInner { get; set; } = new();
        }

        public static class NestedConsumer {
          public static void Check(Holder holder) {
            IReadOnlyHolder ro = holder;
            _ = ro.IntInner.GetValue();
            Outer<Payload>.IReadOnlyInner inner = ro.PayloadInner;
            _ = inner.Value.Code;
          }
        }
        """);
  }
}
