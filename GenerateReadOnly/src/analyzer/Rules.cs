using System;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace readOnly.analyzer;

public static partial class Rules {
  private static DiagnosticDescriptor CreateDiagnosticDescriptor_(
      string id,
      string title,
      string messageFormat,
      DiagnosticSeverity severity = DiagnosticSeverity.Error)
    => new(id,
           title,
           messageFormat,
           "GenerateReadOnlyAnalyzer",
           severity,
           true);

  public static DiagnosticDescriptor TypeMustBePartial { get; }
    = CreateDiagnosticDescriptor_(
        "GRO001",
        "GenerateReadOnly type must be partial",
        $"Type '{{0}}' was annotated with {nameof(GenerateReadOnlyAttribute)}, so it must be partial to accept automatically generated read/write code.");

  public static DiagnosticDescriptor ParentTypeMustBePartial { get; }
    = CreateDiagnosticDescriptor_(
        "GRO002",
        "Container of GenerateReadOnly type must be partial",
        $"Type '{{0}}' contains a type annotated with {nameof(GenerateReadOnlyAttribute)}, so it must be partial to accept automatically generated read/write code.");

  public static DiagnosticDescriptor Exception { get; }
    = CreateDiagnosticDescriptor_(
        "GRO003",
        "Exception",
        "Ran into an exception while processing symbol '{0}',{1}");

  public static DiagnosticDescriptor UnsupportedTargetType { get; }
    = CreateDiagnosticDescriptor_(
        "GRO004",
        "Type cannot implement a generated read-only interface",
        $"Type '{{0}}' is static or a ref struct and cannot be annotated with {nameof(GenerateReadOnlyAttribute)}.");

  public static DiagnosticDescriptor UnsafeReadOnlyCast { get; }
    = CreateDiagnosticDescriptor_(
        "GRO005",
        "Cannot safely convert member to read-only type",
        "Member '{0}' cannot be safely converted from '{1}' to '{2}'. Annotate it with [KeepMutableType] or use a covariant read-only interface.");

  public static DiagnosticDescriptor ReadOnlyInterfaceNameCollision { get; }
    = CreateDiagnosticDescriptor_(
        "GRO006",
        "Generated read-only interface name collides with another type",
        "Type '{0}' generates read-only interface '{1}', which collides with '{2}'.");

  public static DiagnosticDescriptor InvalidConstAttributeUsage { get; }
    = CreateDiagnosticDescriptor_(
        "GRO007",
        "Invalid [Const] usage",
        "Method '{0}' is annotated with [Const], but {1}",
        DiagnosticSeverity.Warning);

  public static Diagnostic CreateDiagnostic(
      ISymbol symbol,
      DiagnosticDescriptor descriptor,
      params object[] messageArgs)
    => Diagnostic.Create(
        descriptor,
        symbol.Locations.FirstOrDefault() ?? Location.None,
        messageArgs.Length > 0 ? messageArgs : [symbol.Name]);

  public static void ReportDiagnostic(
      SyntaxNodeAnalysisContext? context,
      ISymbol symbol,
      DiagnosticDescriptor descriptor,
      params object[] messageArgs)
    => context?.ReportDiagnostic(
        CreateDiagnostic(symbol, descriptor, messageArgs));

  public static Diagnostic CreateExceptionDiagnostic(
      ISymbol symbol,
      Exception exception)
    => Diagnostic.Create(
        Exception,
        symbol.Locations.FirstOrDefault() ?? Location.None,
        exception.Message,
        exception.StackTrace?.Replace("\r\n", "").Replace("\n", "") ?? "");

  public static void ReportExceptionDiagnostic(
      SyntaxNodeAnalysisContext? context,
      ISymbol symbol,
      Exception exception)
    => context?.ReportDiagnostic(
        CreateExceptionDiagnostic(symbol, exception));
}
