using System.Collections.Generic;
using System.Linq;

namespace readOnly.types;

internal static class RoContainerExtensions {
  public static bool TryGetReadOnlyVersion(
      this IRoContainer source,
      out IRoContainer? readOnlyVersion) {
    if (source.IsReadOnlyInterface) {
      readOnlyVersion = source;
      return true;
    }

    readOnlyVersion = source.ParentTypes.FirstOrDefault(
        p => p.IsReadOnlyInterface &&
             p.Symbol.OriginalDefinition.Equals(
                 source.Symbol.OriginalDefinition,
                 Microsoft.CodeAnalysis.SymbolEqualityComparer.Default));
    return readOnlyVersion != null;
  }

  public static IEnumerable<IRoMember> GetDeclaredAndGeneratedMembers(
      this IRoContainer container)
    => container.ExplicitMembers.Concat(container.GeneratedMembers);

  public static IEnumerable<IRoContainer> GetAllParentContainers(
      this IRoContainer container) {
    var visited = new HashSet<IRoContainer>();
    var stack = new Stack<IRoContainer>(container.ParentTypes.Reverse());
    while (stack.Count > 0) {
      var current = stack.Pop();
      if (!visited.Add(current)) {
        continue;
      }

      yield return current;

      for (var i = current.ParentTypes.Count - 1; i >= 0; --i) {
        stack.Push(current.ParentTypes[i]);
      }
    }
  }
}