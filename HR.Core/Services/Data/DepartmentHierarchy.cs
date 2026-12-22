using System;
using System.Collections.Generic;
using System.Linq;

namespace HR.Services.Data
{
    /// <summary>
    /// پیمایش درخت دپارتمان بدون محدودیت عمق. حلقه و جابه‌جایی والد را تشخیص می‌دهد.
    /// </summary>
    public static class DepartmentHierarchy
    {
        public const string SelfParentMessage = "دپارتمان نمی‌تواند والد خودش باشد.";
        public const string CycleMessage = "نمی‌توان زیرمجموعه را به‌عنوان والد انتخاب کرد.";

        public static bool WouldCreateCycle(
            IReadOnlyDictionary<short, short?> parentById,
            short departmentId,
            short? newParentId)
        {
            if (newParentId is not short parentId)
                return false;
            if (parentId == departmentId)
                return true;

            var seen = new HashSet<short> { departmentId };
            var cursor = parentId;
            while (true)
            {
                if (!seen.Add(cursor))
                    return true;
                if (cursor == departmentId)
                    return true;
                if (!parentById.TryGetValue(cursor, out var next) || next is not short ancestor)
                    return false;
                cursor = ancestor;
            }
        }

        public static HashSet<short> CollectDescendants(
            IReadOnlyDictionary<short, short?> parentById,
            short rootId)
        {
            var children = parentById
                .Where(pair => pair.Value.HasValue)
                .ToLookup(pair => pair.Value!.Value, pair => pair.Key);

            var descendants = new HashSet<short>();
            var stack = new Stack<short>();
            stack.Push(rootId);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                foreach (var child in children[current])
                {
                    if (child == rootId || !descendants.Add(child))
                        continue;
                    stack.Push(child);
                }
            }

            return descendants;
        }

        public static HashSet<short> CollectSubtree(
            IReadOnlyDictionary<short, short?> parentById,
            short rootId)
        {
            var subtree = CollectDescendants(parentById, rootId);
            subtree.Add(rootId);
            return subtree;
        }

        public static bool IsEligibleParent(
            IReadOnlyDictionary<short, short?> parentById,
            short? editingId,
            short candidateParentId)
        {
            if (!parentById.ContainsKey(candidateParentId))
                return false;
            if (editingId is not short id)
                return true;
            if (candidateParentId == id)
                return false;
            return !CollectDescendants(parentById, id).Contains(candidateParentId);
        }
    }
}
