using System;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace readOnly.analyzer;

public static partial class Rules {
  private static int diagnosticId_ = 0;

  private static string GetNextDiagnosticId_() {
    var id = Rules.diagnosticId_++;
    return "SCH" + id.ToString("D3");
  }

  private static DiagnosticDescriptor CreateDiagnosticDescriptor_(
      string title,
      string messageFormat)
    => new(Rules.GetNextDiagnosticId_(),
           title,
           messageFormat,
           "GenerateReadOnlyAnalyzer",
           DiagnosticSeverity.Error,
           true);


  public static DiagnosticDescriptor TypeMustBePartial { get; }
    = Rules.CreateDiagnosticDescriptor_(
        "GenerateReadOnly type must be partial",
        $"Type '{{0}}' was annotated with {nameof(GenerateReadOnlyAttribute)}, so it must be partial to accept automatically generated read/write code.");

  public static DiagnosticDescriptor ParentTypeMustBePartial {
    get;
  } = Rules.CreateDiagnosticDescriptor_(
      "Container of GenerateReadOnly type must be partial",
      $"Type '{{0}}' contains a type annotated with {nameof(GenerateReadOnlyAttribute)}, so it must be partial to accept automatically generated read/write code.");

  public static DiagnosticDescriptor Exception { get; }
    = Rules.CreateDiagnosticDescriptor_(
        "Exception",
        "Ran into an exception while processing symbol '{0}',{1}");

  public static DiagnosticDescriptor UnsafeReadOnlyCast { get; }
    = new("GRO005",
          "Cannot safely convert member to read-only type",
          "Member '{0}' cannot be safely converted from '{1}' to '{2}'. Annotate it with [KeepMutableType] or use a covariant read-only interface.",
          "GenerateReadOnlyAnalyzer",
          DiagnosticSeverity.Error,
          true);


  public static Diagnostic CreateDiagnostic(
      ISymbol symbol,
      DiagnosticDescriptor descriptor,
      params object[] messageArgs)
    => Diagnostic.Create(
        descriptor,
        symbol.Locations.First(),
        messageArgs.Length > 0 ? messageArgs : [symbol.Name]);

  public static void ReportDiagnostic(
      SyntaxNodeAnalysisContext? context,
      ISymbol symbol,
      DiagnosticDescriptor descriptor,
      params object[] messageArgs)
    => context?.ReportDiagnostic(
        Rules.CreateDiagnostic(symbol, descriptor, messageArgs));

  public static Diagnostic CreateExceptionDiagnostic(
      ISymbol symbol,
      Exception exception)
    => Diagnostic.Create(
        Rules.Exception,
        symbol.Locations.First(),
        exception.Message,
        exception.StackTrace.Replace("\r\n", "").Replace("\n", ""));

  public static void ReportExceptionDiagnostic(
      SyntaxNodeAnalysisContext? context,
      ISymbol symbol,
      Exception exception)
    => context?.ReportDiagnostic(
        Rules.CreateExceptionDiagnostic(symbol, exception));
}