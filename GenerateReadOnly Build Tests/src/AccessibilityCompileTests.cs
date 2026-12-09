using NUnit.Framework;

using readOnly;


namespace build;

internal interface IInternalOnlyBase {
  int InternalBaseProp { get; }
}

[GenerateReadOnly]
public partial class PublicAccessibilityHost : IInternalOnlyBase {
  public int PublicValue { get; set; }
  internal int InternalValue { get; set; }
  public int PrivateGetValue { private get; set; }
  public int InternalBaseProp => 5;
}

[GenerateReadOnly]
internal partial class InternalAccessibilityHost {
  internal int InternalValue { get; set; }

  [Const]
  internal int GetDoubled() => this.InternalValue * 2;
}

public partial class OuterAccessibilityHost {
  [GenerateReadOnly]
  private partial class PrivateInner {
    public int Value { get; set; }
    internal int InnerInternalValue { get; set; }
  }

  [GenerateReadOnly]
  protected partial class ProtectedInner {
    public int Value { get; set; }
  }

  [GenerateReadOnly]
  protected internal partial class ProtectedInternalInner {
    public int Value { get; set; }
  }

  [GenerateReadOnly]
  private protected partial class PrivateProtectedInner {
    public int Value { get; set; }
  }

  public static int ReadPrivateInner(int value) {
    IReadOnlyPrivateInner ro = new PrivateInner {
        Value = value,
        InnerInternalValue = 10,
    };
    return ro.Value + ro.InnerInternalValue;
  }
}

public class AccessibilityCompileTests {
  [Test]
  public void TestAccessibilityCompilesAndRuns() {
    IReadOnlyPublicAccessibilityHost pub = new PublicAccessibilityHost {
        PublicValue = 7,
        InternalValue = 99,
    };
    Assert.AreEqual(7, pub.PublicValue);

    IReadOnlyInternalAccessibilityHost intl = new InternalAccessibilityHost {
        InternalValue = 12,
    };
    Assert.AreEqual(12, intl.InternalValue);
    Assert.AreEqual(24, intl.GetDoubled());

    Assert.AreEqual(15, OuterAccessibilityHost.ReadPrivateInner(5));
  }
}

