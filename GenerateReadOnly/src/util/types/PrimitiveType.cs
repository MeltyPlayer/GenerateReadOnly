using System.Diagnostics.CodeAnalysis;

namespace readOnly.util.types;

[SuppressMessage("Naming", "CA1720:Identifier contains type name")]
public enum PrimitiveType {
  UNDEFINED,

  BOOLEAN,

  SBYTE,
  BYTE,
  INT16,
  UINT16,
  INT32,
  UINT32,
  INT64,
  UINT64,

  SINGLE,
  DOUBLE,

  CHAR,

  ENUM,
}