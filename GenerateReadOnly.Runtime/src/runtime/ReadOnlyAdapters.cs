using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace readOnly.runtime;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class ReadOnlyAdapters {
  public static TTarget[] ConvertArray<TSource, TTarget>(
      TSource[] source,
      Func<TSource, TTarget> convert)
    => Array.ConvertAll(source, new Converter<TSource, TTarget>(convert));

  public static IEnumerable<TTarget> WrapEnumerable<TSource, TTarget>(
      IEnumerable<TSource> source,
      Func<TSource, TTarget> convert) {
    foreach (var item in source) {
      yield return convert(item);
    }
  }

#if NET5_0_OR_GREATER
  public static IAsyncEnumerable<TTarget> WrapAsyncEnumerable<TSource, TTarget>(
      IAsyncEnumerable<TSource> source,
      Func<TSource, TTarget> convert) {
    return WrapCore_(source, convert);

    static async IAsyncEnumerable<TTarget> WrapCore_(
        IAsyncEnumerable<TSource> src,
        Func<TSource, TTarget> conv,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        System.Threading.CancellationToken cancellationToken = default) {
      var enumerator = src.GetAsyncEnumerator(cancellationToken);
      try {
        while (await enumerator.MoveNextAsync()) {
          yield return conv(enumerator.Current);
        }
      } finally {
        await enumerator.DisposeAsync();
      }
    }
  }
#endif

  public static IReadOnlyCollection<TTarget> WrapCollection<TSource, TTarget>(
      ICollection<TSource> source,
      Func<TSource, TTarget> convert)
    => new ReadOnlyCollectionAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        convert);

  public static IReadOnlyCollection<TTarget>
      WrapReadOnlyCollection<TSource, TTarget>(
          IReadOnlyCollection<TSource> source,
          Func<TSource, TTarget> convert)
    => new ReadOnlyCollectionAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        convert);

  public static IReadOnlyList<TTarget> WrapList<TSource, TTarget>(
      IList<TSource> source,
      Func<TSource, TTarget> convert)
    => new ReadOnlyListAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        i => source[i],
        convert);

  public static IReadOnlyList<TTarget> WrapReadOnlyList<TSource, TTarget>(
      IReadOnlyList<TSource> source,
      Func<TSource, TTarget> convert)
    => new ReadOnlyListAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        i => source[i],
        convert);

#if NET5_0_OR_GREATER
  public static IReadOnlySet<TTarget> WrapSet<TSource, TTarget>(
      ISet<TSource> source,
      Func<TSource, TTarget> convert)
    => new ReadOnlySetAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        item => source.Contains(item),
        convert);

  public static IReadOnlySet<TTarget> WrapReadOnlySet<TSource, TTarget>(
      IReadOnlySet<TSource> source,
      Func<TSource, TTarget> convert)
    => new ReadOnlySetAdapter<TSource, TTarget>(
        source,
        () => source.Count,
        item => source.Contains(item),
        convert);
#endif

  public static IReadOnlyDictionary<TKey, TTargetVal>
      WrapDictionary<TKey, TSourceVal, TTargetVal>(
          IDictionary<TKey, TSourceVal> source,
          Func<TSourceVal, TTargetVal> convertVal)
    => new DictionaryAdapter<TKey, TSourceVal, TTargetVal>(source, convertVal);

  public static IReadOnlyDictionary<TKey, TTargetVal>
      WrapReadOnlyDictionary<TKey, TSourceVal, TTargetVal>(
          IReadOnlyDictionary<TKey, TSourceVal> source,
          Func<TSourceVal, TTargetVal> convertVal)
    => new ReadOnlyDictionaryAdapter<TKey, TSourceVal, TTargetVal>(
        source,
        convertVal);

  public static IReadOnlyDictionary<TTargetKey, TTargetVal>
      WrapDictionaryWithKey<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
          IDictionary<TSourceKey, TSourceVal> source,
          Func<TSourceKey, TTargetKey> convertKey,
          Func<TSourceVal, TTargetVal> convertVal)
    => new DictionaryWithKeyAdapter<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
        source,
        convertKey,
        convertVal);

  public static IReadOnlyDictionary<TTargetKey, TTargetVal>
      WrapReadOnlyDictionaryWithKey<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
          IReadOnlyDictionary<TSourceKey, TSourceVal> source,
          Func<TSourceKey, TTargetKey> convertKey,
          Func<TSourceVal, TTargetVal> convertVal)
    => new ReadOnlyDictionaryWithKeyAdapter<TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
        source,
        convertKey,
        convertVal);

  private sealed class ReadOnlyCollectionAdapter<TSource, TTarget>(
      IEnumerable<TSource> source,
      Func<int> count,
      Func<TSource, TTarget> convert) : IReadOnlyCollection<TTarget> {
    public int Count => count();

    public IEnumerator<TTarget> GetEnumerator() {
      foreach (var item in source) {
        yield return convert(item);
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }

  private sealed class ReadOnlyListAdapter<TSource, TTarget>(
      IEnumerable<TSource> source,
      Func<int> count,
      Func<int, TSource> getAt,
      Func<TSource, TTarget> convert) : IReadOnlyList<TTarget> {
    public int Count => count();
    public TTarget this[int index] => convert(getAt(index));

    public IEnumerator<TTarget> GetEnumerator() {
      foreach (var item in source) {
        yield return convert(item);
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }

#if NET5_0_OR_GREATER
  private sealed class ReadOnlySetAdapter<TSource, TTarget>(
      IEnumerable<TSource> source,
      Func<int> count,
      Func<TSource, bool> containsSource,
      Func<TSource, TTarget> convert) : IReadOnlySet<TTarget> {
    public int Count => count();

    public bool Contains(TTarget item)
      => item is TSource s
          ? containsSource(s)
          : item is null &&
            default(TSource) is null &&
            containsSource(default!);

    public bool IsProperSubsetOf(IEnumerable<TTarget> other)
      => this.ToTargetSet_().IsProperSubsetOf(other);

    public bool IsProperSupersetOf(IEnumerable<TTarget> other)
      => this.ToTargetSet_().IsProperSupersetOf(other);

    public bool IsSubsetOf(IEnumerable<TTarget> other)
      => this.ToTargetSet_().IsSubsetOf(other);

    public bool IsSupersetOf(IEnumerable<TTarget> other)
      => this.ToTargetSet_().IsSupersetOf(other);

    public bool Overlaps(IEnumerable<TTarget> other)
      => this.ToTargetSet_().Overlaps(other);

    public bool SetEquals(IEnumerable<TTarget> other)
      => this.ToTargetSet_().SetEquals(other);

    private HashSet<TTarget> ToTargetSet_() => [.. this];

    public IEnumerator<TTarget> GetEnumerator() {
      foreach (var item in source) {
        yield return convert(item);
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }
#endif

  private sealed class DictionaryAdapter<TKey, TSourceVal, TTargetVal>(
      IDictionary<TKey, TSourceVal> source,
      Func<TSourceVal, TTargetVal> convertVal)
      : IReadOnlyDictionary<TKey, TTargetVal> {
    public int Count => source.Count;
    public IEnumerable<TKey> Keys => source.Keys;

    public IEnumerable<TTargetVal> Values {
      get {
        foreach (var v in source.Values) {
          yield return convertVal(v);
        }
      }
    }

    public TTargetVal this[TKey key] => convertVal(source[key]);
    public bool ContainsKey(TKey key) => source.ContainsKey(key);

    public bool TryGetValue(
        TKey key,
#if NET5_0_OR_GREATER
        [MaybeNullWhen(false)]
#endif
        out TTargetVal value) {
      if (source.TryGetValue(key, out var raw)) {
        value = convertVal(raw);
        return true;
      }

      value = default!;
      return false;
    }

    public IEnumerator<KeyValuePair<TKey, TTargetVal>> GetEnumerator() {
      foreach (var kvp in source) {
        yield return new KeyValuePair<TKey, TTargetVal>(
            kvp.Key,
            convertVal(kvp.Value));
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }

  private sealed class ReadOnlyDictionaryAdapter<TKey, TSourceVal, TTargetVal>(
      IReadOnlyDictionary<TKey, TSourceVal> source,
      Func<TSourceVal, TTargetVal> convertVal)
      : IReadOnlyDictionary<TKey, TTargetVal> {
    public int Count => source.Count;
    public IEnumerable<TKey> Keys => source.Keys;

    public IEnumerable<TTargetVal> Values {
      get {
        foreach (var v in source.Values) {
          yield return convertVal(v);
        }
      }
    }

    public TTargetVal this[TKey key] => convertVal(source[key]);
    public bool ContainsKey(TKey key) => source.ContainsKey(key);

    public bool TryGetValue(
        TKey key,
#if NET5_0_OR_GREATER
        [MaybeNullWhen(false)]
#endif
        out TTargetVal value) {
      if (source.TryGetValue(key, out var raw)) {
        value = convertVal(raw);
        return true;
      }

      value = default!;
      return false;
    }

    public IEnumerator<KeyValuePair<TKey, TTargetVal>> GetEnumerator() {
      foreach (var kvp in source) {
        yield return new KeyValuePair<TKey, TTargetVal>(
            kvp.Key,
            convertVal(kvp.Value));
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }

  private sealed class DictionaryWithKeyAdapter<
      TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
      IDictionary<TSourceKey, TSourceVal> source,
      Func<TSourceKey, TTargetKey> convertKey,
      Func<TSourceVal, TTargetVal> convertVal)
      : IReadOnlyDictionary<TTargetKey, TTargetVal> {
    public int Count => source.Count;

    public IEnumerable<TTargetKey> Keys {
      get {
        foreach (var k in source.Keys) {
          yield return convertKey(k);
        }
      }
    }

    public IEnumerable<TTargetVal> Values {
      get {
        foreach (var v in source.Values) {
          yield return convertVal(v);
        }
      }
    }

    public TTargetVal this[TTargetKey key] =>
        key is TSourceKey sourceKey
            ? convertVal(source[sourceKey])
            : throw new KeyNotFoundException();

    public bool ContainsKey(TTargetKey key)
      => key is TSourceKey sourceKey && source.ContainsKey(sourceKey);

    public bool TryGetValue(
        TTargetKey key,
#if NET5_0_OR_GREATER
        [MaybeNullWhen(false)]
#endif
        out TTargetVal value) {
      if (key is TSourceKey sourceKey &&
          source.TryGetValue(sourceKey, out var raw)) {
        value = convertVal(raw);
        return true;
      }

      value = default!;
      return false;
    }

    public IEnumerator<KeyValuePair<TTargetKey, TTargetVal>> GetEnumerator() {
      foreach (var kvp in source) {
        yield return new KeyValuePair<TTargetKey, TTargetVal>(
            convertKey(kvp.Key),
            convertVal(kvp.Value));
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }

  private sealed class ReadOnlyDictionaryWithKeyAdapter<
      TSourceKey, TSourceVal, TTargetKey, TTargetVal>(
      IReadOnlyDictionary<TSourceKey, TSourceVal> source,
      Func<TSourceKey, TTargetKey> convertKey,
      Func<TSourceVal, TTargetVal> convertVal)
      : IReadOnlyDictionary<TTargetKey, TTargetVal> {
    public int Count => source.Count;

    public IEnumerable<TTargetKey> Keys {
      get {
        foreach (var k in source.Keys) {
          yield return convertKey(k);
        }
      }
    }

    public IEnumerable<TTargetVal> Values {
      get {
        foreach (var v in source.Values) {
          yield return convertVal(v);
        }
      }
    }

    public TTargetVal this[TTargetKey key] =>
        key is TSourceKey sourceKey
            ? convertVal(source[sourceKey])
            : throw new KeyNotFoundException();

    public bool ContainsKey(TTargetKey key)
      => key is TSourceKey sourceKey && source.ContainsKey(sourceKey);

    public bool TryGetValue(
        TTargetKey key,
#if NET5_0_OR_GREATER
        [MaybeNullWhen(false)]
#endif
        out TTargetVal value) {
      if (key is TSourceKey sourceKey &&
          source.TryGetValue(sourceKey, out var raw)) {
        value = convertVal(raw);
        return true;
      }

      value = default!;
      return false;
    }

    public IEnumerator<KeyValuePair<TTargetKey, TTargetVal>> GetEnumerator() {
      foreach (var kvp in source) {
        yield return new KeyValuePair<TTargetKey, TTargetVal>(
            convertKey(kvp.Key),
            convertVal(kvp.Value));
      }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
  }
}

