using System;
using System.Linq;
using System.Windows.Forms;
using MyCodex.WinForms.Controls;

namespace MyCodex.WinForms.Forms
{
    internal static class ChatHistoryVisibleItemsUpdater
    {
        // Returns true only when the visible rows changed. Turn metadata is updated in place.
        internal static bool Apply(ListBox.ObjectCollection items, ChatHistoryItem[] visibleItems)
        {
            if (items == null)
            {
                throw new ArgumentNullException(nameof(items));
            }

            visibleItems = visibleItems ?? Array.Empty<ChatHistoryItem>();
            var changed = false;
            var commonCount = Math.Min(items.Count, visibleItems.Length);

            for (var i = 0; i < commonCount; i++)
            {
                var currentItem = items[i] as ChatHistoryItem;
                var nextItem = visibleItems[i];
                if (HasSamePresentation(currentItem, nextItem))
                {
                    if (currentItem != null && !ReferenceEquals(currentItem, nextItem))
                    {
                        currentItem.Sender = nextItem.Sender;
                        currentItem.ThreadId = nextItem.ThreadId;
                        currentItem.TurnId = nextItem.TurnId;
                        currentItem.TurnIndex = nextItem.TurnIndex;
                        currentItem.TurnCount = nextItem.TurnCount;
                    }
                    continue;
                }

                changed = true;
                items[i] = nextItem;
            }

            for (var i = items.Count - 1; i >= visibleItems.Length; i--)
            {
                changed = true;
                items.RemoveAt(i);
            }

            if (items.Count == visibleItems.Length) return changed;

            if (visibleItems.Length == items.Count + 1)
                items.Add(visibleItems[items.Count]);
            else
                items.AddRange(items.Count == 0 ? visibleItems : visibleItems.Skip(items.Count).ToArray());
            return true;
        }

        private static bool HasSamePresentation(ChatHistoryItem left, ChatHistoryItem right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null)
            {
                return false;
            }

            return left.Category == right.Category &&
                   string.Equals(left.DisplayText, right.DisplayText, StringComparison.Ordinal) &&
                   string.Equals(left.FullText, right.FullText, StringComparison.Ordinal) &&
                   string.Equals(left.AccessibleText, right.AccessibleText, StringComparison.Ordinal) &&
                   string.Equals(left.MarkdownText, right.MarkdownText, StringComparison.Ordinal);
        }
    }
}
