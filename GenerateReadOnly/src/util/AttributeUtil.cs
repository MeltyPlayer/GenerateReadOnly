using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using readOnly.util.asserts;


namespace readOnly.util;

public static class AttributeUtil {
  public static TAttribute Instantiate<TAttribute>(
      this AttributeData attributeData,
      ISymbol attachedSymbol)
    => Asserts.AsA<TAttribute>(
        attributeData.Instantiate(typeof(TAttribute), attachedSymbol));

  public static Attribute Instantiate(
      this AttributeData attributeData,
      Type attributeType,
      ISymbol attachedSymbol) {
    var parameters = attributeData.AttributeConstructor?.Parameters
        ?? throw new InvalidOperationException(
            $"Failed to resolve constructor parameters for {attributeType}");

    var constructor =
        attributeType.GetConstructors()
                     .FirstOrDefault(c => {
                                       var cParameters = c.GetParameters();
                                       if (cParameters.Length !=
                                           parameters.Length) {
                                         return false;
                                       }

                                       for (var i = 0;
                                            i < parameters.Length;
                                            ++i) {
                                         if (parameters[i].Name !=
                                             cParameters[i].Name) {
                                           return false;
                                         }
                                       }

                                       return true;
                                     });
    if (constructor == null) {
      throw new InvalidOperationException(
          $"Failed to find constructor for {attributeType}");
    }

    var attributeSyntax =
        attributeData.ApplicationSyntaxReference?.GetSyntax() as
            AttributeSyntax;
    var argumentSyntaxList = attributeSyntax?.ArgumentList?.Arguments;
    var argumentText = argumentSyntaxList?.Select(arg => arg.ToString())
                                         .ToArray();

    ISymbol parentType;
    if (attachedSymbol is IMethodSymbol or IFieldSymbol or IPropertySymbol) {
      parentType = attachedSymbol.ContainingType;
    } else {
      parentType = attachedSymbol;
    }

    var expectedParameterCount = constructor.GetParameters().Length;
    var arguments =
        attributeData
            .ConstructorArguments
            .Select((a, i) => a.Value is string && argumentText != null && i < argumentText.Length
                        ? NameofUtil
                            .GetChainedAccessFromCallerArgumentExpression(
                                parentType,
                                argumentText[i])
                        : a.Value)
            .Concat(
                Enumerable.Repeat(Type.Missing,
                                  Math.Max(0,
                                           expectedParameterCount -
                                           attributeData.ConstructorArguments
                                               .Length)))
            .ToArray();

   return Asserts.AsA<Attribute>(constructor.Invoke(
        BindingFlags.OptionalParamBinding |
        BindingFlags.InvokeMethod |
        BindingFlags.CreateInstance,
        null,
        arguments,
        CultureInfo.InvariantCulture));
  }
}