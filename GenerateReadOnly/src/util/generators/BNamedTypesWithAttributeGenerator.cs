using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using readOnly.analyzer;
using readOnly.util.symbols;

namespace readOnly.util.generators;

public abstract class BNamedTypesWithAttributeGenerator<TAttribute>
    : IIncrementalGenerator where TAttribute : Attribute {
  internal abstract bool FilterNamedTypesBeforeGenerating(
      TypeDeclarationSyntax syntax,
      INamedTypeSymbol symbol);

  internal abstract IEnumerable<(string fileName, string source)>
      GenerateSourcesForNamedType(
          INamedTypeSymbol symbol,
          SemanticModel semanticModel,
          TypeDeclarationSyntax syntax);

  public void Initialize(IncrementalGeneratorInitializationContext context) {
    var attributeFullName = typeof(TAttribute).FullName!;
    var sourceBatches =
        context.SyntaxProvider.ForAttributeWithMetadataName(
            attributeFullName,
            (syntaxNode, _) => syntaxNode is TypeDeclarationSyntax,
            (attrContext, cancellationToken) => {
              if (attrContext.TargetNode is not TypeDeclarationSyntax syntax ||
                  attrContext.TargetSymbol is not INamedTypeSymbol symbol) {
                return null;
              }

              // Deduplicate partial types annotated on multiple declarations by
              // only emitting for the earliest attributed declaration.
              if (!IsCanonicalAttributedDeclaration_(
                      symbol,
                      syntax,
                      cancellationToken)) {
                return null;
              }

              if (!this.FilterNamedTypesBeforeGenerating(syntax, symbol)) {
                return null;
              }

              try {
                var sources = this
                    .GenerateSourcesForNamedType(
                        symbol,
                        attrContext.SemanticModel,
                        syntax)
                    .ToImmutableArray();
                return new GeneratedSourceBatch(sources, null);
              } catch (Exception e) {
                var loc = symbol.Locations.FirstOrDefault() ??
                          syntax.GetLocation();
                var lineSpan = loc.GetLineSpan();
                var error = new EquatableGeneratorError(
                    e.Message,
                    e.StackTrace?.Replace("\r\n", "").Replace("\n", "") ?? "",
                    lineSpan.Path,
                    loc.SourceSpan,
                    lineSpan.Span);
                return new GeneratedSourceBatch(
                    ImmutableArray<(string, string)>.Empty,
                    error);
              }
            })
            .Where(batch => batch is not null);

    context.RegisterSourceOutput(
        sourceBatches,
        (spc, batch) => {
          if (batch is null) {
            return;
          }

          if (batch.Error is { } err) {
            var location = string.IsNullOrEmpty(err.FilePath)
                ? Location.None
                : Location.Create(err.FilePath, err.TextSpan, err.LineSpan);
            spc.ReportDiagnostic(
                Diagnostic.Create(
                    Rules.Exception,
                    location,
                    err.Message,
                    err.StackTrace));
            return;
          }

          foreach (var (fileName, source) in batch.Sources) {
            spc.AddSource(fileName, source);
          }
        });
  }

  private static bool IsCanonicalAttributedDeclaration_(
      INamedTypeSymbol symbol,
      TypeDeclarationSyntax currentSyntax,
      System.Threading.CancellationToken cancellationToken) {
    var canonical = symbol
        .GetAttributes()
        .Where(a => a.AttributeClass?.IsType<TAttribute>() ?? false)
        .Select(a => a.ApplicationSyntaxReference?.GetSyntax(cancellationToken)
                      ?.Parent?.Parent as TypeDeclarationSyntax)
        .Where(s => s is not null)
        .OrderBy(s => s!.SyntaxTree.FilePath, StringComparer.Ordinal)
        .ThenBy(s => s!.SpanStart)
        .FirstOrDefault();

    return canonical == null || ReferenceEquals(canonical, currentSyntax);
  }

  private sealed class EquatableGeneratorError(
      string message,
      string stackTrace,
      string filePath,
      TextSpan textSpan,
      LinePositionSpan lineSpan) : IEquatable<EquatableGeneratorError> {
    public string Message { get; } = message;
    public string StackTrace { get; } = stackTrace;
    public string FilePath { get; } = filePath;
    public TextSpan TextSpan { get; } = textSpan;
    public LinePositionSpan LineSpan { get; } = lineSpan;

    public bool Equals(EquatableGeneratorError? other) {
      if (other is null) {
        return false;
      }

      return string.Equals(this.Message, other.Message, StringComparison.Ordinal) &&
             string.Equals(this.StackTrace, other.StackTrace, StringComparison.Ordinal) &&
             string.Equals(this.FilePath, other.FilePath, StringComparison.Ordinal) &&
             this.TextSpan.Equals(other.TextSpan) &&
             this.LineSpan.Equals(other.LineSpan);
    }

    public override bool Equals(object? obj)
      => this.Equals(obj as EquatableGeneratorError);

    public override int GetHashCode() {
      unchecked {
        var hash = StringComparer.Ordinal.GetHashCode(this.Message);
        hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.FilePath);
        hash = (hash * 397) ^ this.TextSpan.GetHashCode();
        return hash;
      }
    }
  }

  private sealed class GeneratedSourceBatch(
      ImmutableArray<(string FileName, string Source)> sources,
      EquatableGeneratorError? error) : IEquatable<GeneratedSourceBatch> {
    public ImmutableArray<(string FileName, string Source)> Sources { get; }
      = sources;
    public EquatableGeneratorError? Error { get; } = error;

    public bool Equals(GeneratedSourceBatch? other) {
      if (other is null) {
        return false;
      }

      if (ReferenceEquals(this, other)) {
        return true;
      }

      if (!Equals(this.Error, other.Error) ||
          this.Sources.Length != other.Sources.Length) {
        return false;
      }

      for (var i = 0; i < this.Sources.Length; ++i) {
        if (!string.Equals(this.Sources[i].FileName,
                           other.Sources[i].FileName,
                           StringComparison.Ordinal) ||
            !string.Equals(this.Sources[i].Source,
                           other.Sources[i].Source,
                           StringComparison.Ordinal)) {
          return false;
        }
      }

      return true;
    }

    public override bool Equals(object? obj)
      => this.Equals(obj as GeneratedSourceBatch);

    public override int GetHashCode() {
      unchecked {
        var hash = this.Error?.GetHashCode() ?? 0;
        foreach (var (fileName, source) in this.Sources) {
          hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(fileName);
          hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(source);
        }
        return hash;
      }
    }
  }
}
