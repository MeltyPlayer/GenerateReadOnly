using System.Text;

using Microsoft.CodeAnalysis;


namespace readOnly.util.symbols;

public static class SymbolUtil {
  public static string GetUniqueNameForGenerator(this ISymbol symbol) {
    var sb = new StringBuilder();

    var namespaceLabel = symbol.GetNamespaceBlockLabel();
    if (namespaceLabel != null) {
      sb.Append(namespaceLabel)
        .Append('.');
    } else {
      sb.Append("global.");
    }

    var declaringTypes = symbol.GetDeclaringTypesDownward();
    foreach (var declaringType in declaringTypes) {
      sb.Append(declaringType.Name);
      if (declaringType.Arity > 0) {
        sb.Append('_').Append(declaringType.Arity);
      }
      sb.Append('.');
    }

    sb.Append(symbol.Name)
      .Append('_')
      .Append(symbol.GetArity());

    return sb.ToString();
  }

  public static int GetArity(this ISymbol symbol)
    => (symbol as INamedTypeSymbol)?.TypeArguments.Length ?? 0;

  public static bool Exists(this ISymbol symbol)
    => symbol is not IErrorTypeSymbol;
}