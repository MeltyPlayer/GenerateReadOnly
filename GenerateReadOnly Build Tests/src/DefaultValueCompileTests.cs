using System.Threading;

using NUnit.Framework;

using readOnly;


namespace build;

public struct DefaultCustomStruct {
  public int Value { get; set; }
}

[GenerateReadOnly]
public partial class DefaultValueHost {
  [Const]
  public (string S, char C, float F, float Nan, double Inf, decimal M, CancellationToken Ct, DefaultCustomStruct Custom)
      Echo(
          string s = "a\"b\nc\\d\t",
          char c = '\'',
          float f = 1.5f,
          float nan = float.NaN,
          double inf = double.PositiveInfinity,
          decimal m = 2.25m,
          CancellationToken ct = default,
          DefaultCustomStruct custom = default)
    => (s, c, f, nan, inf, m, ct, custom);
}

public class DefaultValueCompileTests {
  [Test]
  public void TestDefaultParameterValuesCompileAndPreserveDefaults() {
    IReadOnlyDefaultValueHost ro = new DefaultValueHost();
    var result = ro.Echo();

    Assert.AreEqual("a\"b\nc\\d\t", result.S);
    Assert.AreEqual('\'', result.C);
    Assert.AreEqual(1.5f, result.F);
    Assert.IsTrue(float.IsNaN(result.Nan));
    Assert.IsTrue(double.IsPositiveInfinity(result.Inf));
    Assert.AreEqual(2.25m, result.M);
    Assert.AreEqual(default(CancellationToken), result.Ct);
    Assert.AreEqual(default(DefaultCustomStruct), result.Custom);
  }
}

