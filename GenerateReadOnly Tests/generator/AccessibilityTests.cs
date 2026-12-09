using NUnit.Framework;


namespace readOnly.generator;

internal class AccessibilityTests {
  [Test]
  public void TestPublicTypeExcludesInternalAndPrivateGetMembersAndInternalParents() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        internal interface IInternalConst {
          int Secret { get; }
        }

        [GenerateReadOnly]
        public partial class PublicHost : IInternalConst {
          public int PublicProp { get; set; }
          internal int InternalProp { get; set; }
          public int PrivateGetProp { private get; set; }
          public int InternalGetProp { internal get; set; }
          [Const]
          internal int InternalMethod() => 0;
          public int Secret => 1;
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        public partial class PublicHost : IReadOnlyPublicHost {
          int IReadOnlyPublicHost.PublicProp => PublicProp;
          int IInternalConst.Secret => Secret;
          int IReadOnlyPublicHost.Secret => Secret;
        }

        public partial interface IReadOnlyPublicHost {
          public int PublicProp { get; }
          public int Secret { get; }
        }

        """);
  }

  [Test]
  public void TestInternalTypeIncludesInternalMembers() {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        internal partial class InternalHost {
          internal int InternalProp { get; set; }
          [Const]
          internal int InternalMethod() => 0;
        }
        """,
        """
        #nullable enable

        namespace foo.bar;

        internal partial class InternalHost : IReadOnlyInternalHost {
          int IReadOnlyInternalHost.InternalMethod() => InternalMethod();
          int IReadOnlyInternalHost.InternalProp => InternalProp;
        }

        internal partial interface IReadOnlyInternalHost {
          internal int InternalMethod();
          internal int InternalProp { get; }
        }

        """);
  }

  [Test]
  [TestCase("private")]
  [TestCase("protected")]
  [TestCase("protected internal")]
  [TestCase("private protected")]
  public void TestNestedNonPublicTypesUseValidInterfaceMemberAccessibility(
      string accessibility) {
    ReadOnlyGeneratorTestUtil.AssertGenerated(
        $$"""
          using readOnly;

          namespace foo.bar;

          public partial class Outer {
            [GenerateReadOnly]
            {{accessibility}} partial class Inner {
              public int Value { get; set; }
            }
          }
          """,
        $$"""
          #nullable enable

          namespace foo.bar;

          public partial class Outer {
            {{accessibility}} partial class Inner : IReadOnlyInner {
              int IReadOnlyInner.Value => Value;
            }
            
            {{accessibility}} partial interface IReadOnlyInner {
              public int Value { get; }
            }
          }

          """);
  }
}
