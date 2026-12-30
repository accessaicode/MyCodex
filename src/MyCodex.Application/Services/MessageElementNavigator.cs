using System;
using System.Collections.Generic;
using System.Linq;

namespace MyCodex.Application.Services
{
    public enum MessageElementKind
    {
        Heading, Paragraph, Quote, Link, Image, File, List, Item, Task, Code, InlineCode, Table, Separator, Command
    }

    public sealed class MessageElement
    {
        public MessageElementKind Kind { get; set; }
        public int Level { get; set; }
        public int Start { get; set; }
        public int End { get; set; }
        public string Value { get; set; }
        public string Caption { get; set; }
        public string Language { get; set; }
        public bool IsLink { get; set; }
        public bool IsChecked { get; set; }
        public bool Contains(int offset) => Start <= offset && offset < End;

        public bool Matches(char key)
        {
            switch (key)
            {
                case 'H': return Kind == MessageElementKind.Heading;
                case 'Q': return Kind == MessageElementKind.Quote;
                case 'K': return Kind == MessageElementKind.Link || IsLink;
                case 'G': return Kind == MessageElementKind.Image;
                case 'F': return Kind == MessageElementKind.File ||
                    (Kind == MessageElementKind.Image && MessageReference.IsFile(Value, true));
                case 'P': return Kind == MessageElementKind.Paragraph;
                case 'C': return Kind == MessageElementKind.Code;
                case 'J': return Kind == MessageElementKind.Command;
                case 'L': return Kind == MessageElementKind.List;
                case 'I': return Kind == MessageElementKind.Item || Kind == MessageElementKind.Task;
                case 'X': return Kind == MessageElementKind.Task;
                case 'T': return Kind == MessageElementKind.Table;
                case 'S': return Kind == MessageElementKind.Separator;
                default: return key >= '1' && key <= '6' && Kind == MessageElementKind.Heading && Level == key - '0';
            }
        }
    }

    public sealed class MessageElementNavigator
    {
        public const string Keys = "HQKGFPCJLIXTS123456,";
        private readonly IReadOnlyList<MessageElement> _elements;

        public MessageElementNavigator(IReadOnlyList<MessageElement> elements)
        {
            _elements = elements;
        }

        public MessageElement Find(char key, bool previous, int start, int length, MessageElement current)
        {
            if (key == ',')
            {
                var block = _elements.LastOrDefault(e => e.Contains(start) &&
                    (e.Matches('L') || e.Matches('Q') || e.Matches('C') || e.Matches('T')));
                if (block == null || previous) return block;
                return _elements.FirstOrDefault(e => e.Start >= block.End && e.Caption != null);
            }

            var cursor = previous ? start : start + length;
            bool atCurrent = current != null && current.Start == start && length == 0 && current.Matches(key);
            bool passed = !atCurrent;
            for (int i = previous ? _elements.Count - 1 : 0; i >= 0 && i < _elements.Count; i += previous ? -1 : 1)
            {
                var e = _elements[i];
                if (!passed)
                {
                    passed = e == current;
                    continue;
                }
                if (e.Matches(key) && (previous ? e.Start < cursor || (atCurrent && e.Start == cursor) : e.Start >= cursor))
                    return e;
            }
            return null;
        }

        public MessageElement At(int offset, MessageElement current)
        {
            if (current != null && current.Contains(offset)) return current;
            // Prefer embedded actions, keeping Enter-to-copy for code that also has a command.
            MessageElement block = null, other = null;
            for (int i = _elements.Count - 1; i >= 0; i--)
            {
                var e = _elements[i];
                if (!e.Contains(offset)) continue;
                if (e.Matches('F') || e.Matches('K') || e.Matches('C') ||
                    e.Kind == MessageElementKind.InlineCode || e.Kind == MessageElementKind.Image) return e;
                if (block == null && (e.Matches('Q') || e.Matches('T') || e.Matches('I'))) block = e;
                if (other == null) other = e;
            }
            return block ?? other;
        }
    }
}
