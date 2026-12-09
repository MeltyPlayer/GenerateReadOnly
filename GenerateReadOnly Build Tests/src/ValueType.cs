using readOnly;

namespace build;

[GenerateReadOnly]
public partial interface IFooBar {
  [Const]
  public ISomeType<IValueType> Method(ISomeType<IValueType> value) {
    return value;
  }

  public ISomeType<IValueType> Property { get; set; }

  public ISomeType<IValueType> this[ISomeType<IValueType> foo] { get; set; }
}