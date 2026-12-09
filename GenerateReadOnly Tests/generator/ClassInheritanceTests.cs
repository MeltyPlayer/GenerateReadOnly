using NUnit.Framework;

namespace readOnly.generator;

internal class ClassInheritanceTests {
  [Test]
  public void TestNonGenerateReadOnlyBaseClassWithVirtualAndOverrideMembers() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        public class PlainBase {
          public virtual int BaseProp => 1;
          [Const]
          public virtual int Compute() => 2;
        }

        [GenerateReadOnly]
        public partial class DerivedRo : PlainBase {
          public override int BaseProp => 10;
          public int OwnProp { get; set; }

          [Const]
          public override int Compute() => 20;
        }
        """);
  }

  [Test]
  public void TestClassToClassGenerateReadOnlyWithOverrideAndNewMembers() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class BaseRo {
          public virtual int VirtualProp { get; set; } = 1;
          public int ShadowedProp { get; set; } = 2;

          [Const]
          public virtual string Describe() => "base";

          [Const]
          public string ShadowedMethod() => "base-shadow";
        }

        [GenerateReadOnly]
        public partial class DerivedRo : BaseRo {
          public override int VirtualProp { get; set; } = 3;
          public new string ShadowedProp { get; set; } = "derived";

          [Const]
          public override string Describe() => "derived";

          [Const]
          public new int ShadowedMethod() => 42;
        }

        public static class InheritanceConsumer {
          public static void Check(DerivedRo d) {
            IReadOnlyDerivedRo ro = d;
            IReadOnlyBaseRo baseRo = d;
            _ = ro.VirtualProp;
            _ = ro.ShadowedProp;
            _ = ro.Describe();
            _ = ro.ShadowedMethod();
            _ = baseRo.ShadowedProp;
            _ = baseRo.ShadowedMethod();
          }
        }
        """,
        allowWarnings: false);
  }

  [Test]
  public void TestClassInheritsRoThroughPlainMiddleClass() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial class RootRo {
          public int RootValue { get; set; }
        }

        public class PlainMiddle : RootRo {
          public int MiddleValue => 5;
        }

        [GenerateReadOnly]
        public partial class LeafRo : PlainMiddle {
          public int LeafValue { get; set; }
        }

        public static class MultiHopConsumer {
          public static void Check(LeafRo leaf) {
            IReadOnlyLeafRo ro = leaf;
            IReadOnlyRootRo rootRo = ro;
            _ = ro.LeafValue;
            _ = rootRo.RootValue;
          }
        }
        """);
  }

  [Test]
  public void TestDefaultValuesAndVarianceCompileWithGenerated() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """"
        using readOnly;
        using System;
        using System.Collections.Generic;
        using System.Threading;

        namespace foo.bar;

        public struct MyValue {
          public int X;
        }

        [GenerateReadOnly]
        public partial class DefaultAndVarianceRo<T> {
          public List<T> Items { get; set; } = [];
          public int[] Numbers { get; set; } = [];

          [Const]
          public T GetFirst() => Items[0];

          [Const]
          public string FormatDefaults(
              string s = "a\"b\nc\\d\t",
              char c = '\\',
              float f = 1.5f,
              MyValue value = default,
              CancellationToken ct = default)
            => $"{s}:{c}:{f}:{value.X}:{ct.IsCancellationRequested}";
        }

        [GenerateReadOnly]
        public partial class InvariantMethodConstraintRo<T> {
          [Const]
          public bool IsSub<S>(S candidate) where S : T => candidate != null;
        }
        """");
  }
}

