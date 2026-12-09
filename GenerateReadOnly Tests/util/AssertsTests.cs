using NUnit.Framework;

namespace readOnly.util.asserts;

internal class AssertsTests {
  [Test]
  public void TestAllAssertionHelpersPassAndFailWithCleanStackTrace() {
    Assert.IsTrue(Asserts.True(true));
    Assert.IsTrue(Asserts.False(false));
    Assert.IsTrue(Asserts.Nonnull("ok"));
    Assert.AreEqual("ok", Asserts.CastNonnull<string>("ok"));
    Asserts.Null(null);

    var obj = new object();
    Assert.IsTrue(Asserts.Same(obj, obj));
    Asserts.Equal(new[] { 1, 2 }, new[] { 1, 2 });
    Assert.IsTrue(Asserts.AllEqual("x", "x", "x"));
    Assert.IsTrue(Asserts.AllEqual("only"));
    Assert.Throws<Asserts.AssertionException>(() => Asserts.AllEqual("x", "y"));
    Assert.IsTrue(Asserts.Equal(42, 42));
    Assert.IsTrue(Asserts.Equal("abc", "abc", null));
    Assert.AreEqual("hello", Asserts.AsA<string>("hello"));
    Assert.AreEqual("val", Asserts.Assert<string>("val"));

    var lengthMismatch = Assert.Throws<Asserts.AssertionException>(
        () => Asserts.Equal(new[] { 1 }, new[] { 1, 2 }));
    Assert.IsNotNull(lengthMismatch);
    StringAssert.DoesNotContain("Asserts.", lengthMismatch!.StackTrace);

    var valueMismatch = Assert.Throws<Asserts.AssertionException>(
        () => Asserts.Equal(new[] { 1, 2 }, new[] { 1, 3 }));
    Assert.IsNotNull(valueMismatch);

    Assert.Throws<Asserts.AssertionException>(
        () => Asserts.Equal(1, 2));
    Assert.Throws<Asserts.AssertionException>(
        () => Asserts.AsA<int>("not-an-int"));
    Assert.Throws<Asserts.AssertionException>(
        () => Asserts.False(true));
  }
}
