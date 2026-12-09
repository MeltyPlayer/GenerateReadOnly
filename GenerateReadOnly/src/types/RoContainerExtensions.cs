using System.Collections.Generic;
using System.Linq;

namespace readOnly.types;

internal static class RoContainerExtensions {
  public static IEnumerable<IRoMember> GetDeclaredAndGeneratedMembers(
      this IRoContainer container)
    => container.ExplicitMembers.Concat(container.GeneratedMembers);
}