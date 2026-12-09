using System;
using System.Collections.Generic;

using readOnly;


namespace build;

[GenerateReadOnly]
public partial interface IDoesNotAddInVariance<T> {
  [Const]
  public bool TryGetSet(out ISet<T> list);
}

[GenerateReadOnly]
public partial interface IOkayToAddVariance<T> {
  [Const]
  public void PassGetSet(ISet<T> list);
}

[GenerateReadOnly]
public partial interface IFinCollection<out T>;

[GenerateReadOnly]
public partial interface ISubTypeDictionary<TKey, TValue>
    : IFinCollection<(TKey Key, TValue Value)> {
  [Const]
  TValueSub Get<TValueSub>(TKey key) where TValueSub : TValue;
}

[GenerateReadOnly]
public partial interface IArrayVariance<T> {
  T[] Items { get; set; }
}

[GenerateReadOnly]
public partial interface IMultiPropertyVariance<T> {
  IEnumerable<T> First { get; }
  ISet<T> Second { get; }
}

public interface IOutParent<out T>;
public interface IInParent<in T>;

[GenerateReadOnly]
public partial interface IConflictingParentsVariance<T>
    : IOutParent<T>, IInParent<T>;

[GenerateReadOnly]
public partial interface ICallbackVariance<T> {
  [Const]
  void Invoke(Action<T> callback);
}

[GenerateReadOnly]
public partial interface IContravariantReturnVariance<T> {
  IInParent<T> Property { get; }
}

[GenerateReadOnly]
public partial interface IMethodConstraintVariance<T> {
  [Const]
  void Foo<S>() where S : T;
}

[GenerateReadOnly]
public partial interface IListReturnCovariance<T> {
  List<T> Items { get; set; }
}