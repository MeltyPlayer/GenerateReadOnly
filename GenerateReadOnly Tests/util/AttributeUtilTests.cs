using System;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using NUnit.Framework;

using readOnly.generator;

namespace readOnly.util;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property)]
public sealed class SampleAttrAttribute(string name, int count = 5) : Attribute {
  public string Name { get; } = name;
  public int Count { get; } = count;
}

internal class AttributeUtilTests {
  [Test]
  public void TestInstantiateWithNameofAndOptionalArgument() {
    var tree = CSharpSyntaxTree.ParseText(
        """
        using readOnly.util;

        namespace foo;

        [SampleAttr(nameof(Target.Prop))]
        public class Target {
          public int Prop { get; set; }

          [SampleAttr(nameof(Prop), 9)]
          public void Run() { }
        }
        """);
    var compilation = ReadOnlyGeneratorTestUtil.Compilation
        .Clone()
        .AddReferences(
            MetadataReference.CreateFromFile(
                typeof(SampleAttrAttribute).Assembly.Location))
        .AddSyntaxTrees(tree);

    var targetSymbol = compilation.GetTypeByMetadataName("foo.Target")!;
    var attrData = targetSymbol.GetAttributes().Single();
    var instantiated = attrData.Instantiate<SampleAttrAttribute>(targetSymbol);

    Assert.AreEqual("Prop", instantiated.Name);
    Assert.AreEqual(5, instantiated.Count);

    var methodSymbol = targetSymbol.GetMembers("Run").Single();
    var methodAttr = methodSymbol.GetAttributes().Single();
    var methodInst = methodAttr.Instantiate<SampleAttrAttribute>(methodSymbol);
    Assert.AreEqual("Prop", methodInst.Name);
    Assert.AreEqual(9, methodInst.Count);
  }

  [Test]
  public void TestInstantiateThrowsWhenConstructorSignatureDoesNotMatch() {
    var tree = CSharpSyntaxTree.ParseText(
        """
        using readOnly.util;

        namespace foo;

        [SampleAttr("abc")]
        public class Target;
        """);
    var compilation = ReadOnlyGeneratorTestUtil.Compilation
        .Clone()
        .AddReferences(
            MetadataReference.CreateFromFile(
                typeof(SampleAttrAttribute).Assembly.Location))
        .AddSyntaxTrees(tree);

    var targetSymbol = compilation.GetTypeByMetadataName("foo.Target")!;
    var attrData = targetSymbol.GetAttributes().Single();

    Assert.Throws<InvalidOperationException>(
        () => attrData.Instantiate(typeof(ObsoleteAttribute), targetSymbol));
  }
}
