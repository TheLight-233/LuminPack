using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace LuminPack.SourceGenerator.Next.Rendering;

/// <summary>Reads the explicit declaration and call contracts emitted by the source writers.</summary>
/// <remarks>This scanner handles generated text only. It never binds code or reparses a consuming compilation.</remarks>
internal static class GeneratedText
{
    private static readonly char[] LiteralOrComment = { '"', '\'', '/' };
    internal static readonly Regex Classes = new(@"(?m)^\s*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly)\s+)*(?:class|struct|interface|enum)\s+(\w+)", RegexOptions.Compiled);
    private static readonly Regex Methods = new(@"(?m)^(?<indent>[ \t]*)(?:public|internal|private|protected)\s+static\s+(?:unsafe\s+)?(?:ref\s+)?[\w@.:<>?,\[\]]+\s+(?<name>\w+)\s*(?=<|\()", RegexOptions.Compiled);
    internal static readonly Regex Calls = new(@"(?<![\w@])(?<target>(?:global::)?[A-Za-z_@][\w@]*(?:\.[A-Za-z_@][\w@]*)*)\s*(?=<|\()", RegexOptions.Compiled);
    internal static readonly Regex Words = new(@"(?<![\w@.:])[A-Za-z_@][\w@]*", RegexOptions.Compiled);

    /// <summary>Checks a generated line for a possible literal or comment.</summary>
    /// <param name="text">The original generated text.</param>
    /// <param name="start">The first character of the line.</param>
    /// <param name="length">The number of characters in the line.</param>
    /// <returns>Whether the range may contain a literal or comment.</returns>
    internal static bool MayContainLiteral(string text, int start, int length) =>
        text.IndexOfAny(LiteralOrComment, start, length) >= 0;

    /// <summary>Parses one generated line if its text may contain a literal or comment.</summary>
    /// <param name="text">The original generated text.</param>
    /// <param name="start">The first character of the line.</param>
    /// <param name="length">The number of characters in the line.</param>
    /// <returns>The root for token checks, or null when no literal or comment can occur.</returns>
    /// <remarks>The source writers render wire constants as single-line C# literals.</remarks>
    internal static SyntaxNode? ParseLiteralLine(string text, int start, int length) =>
        MayContainLiteral(text, start, length)
            ? CSharpSyntaxTree.ParseText(start == 0 && length == text.Length ? text : text.Substring(start, length)).GetRoot()
            : null;

    /// <summary>Finds the closing delimiter while skipping generated string and character literals.</summary>
    /// <param name="close">The closing delimiter.</param>
    /// <param name="open">The opening delimiter.</param>
    /// <param name="start">The inclusive character offset.</param>
    /// <param name="text">The original generated text.</param>
    /// <returns>The closing delimiter offset, or minus one for an incomplete range.</returns>
    internal static int Close(string text, int start, char open, char close) => Close(text, start, text.Length, open, close);

    /// <summary>Finds a matching delimiter within the existing source range.</summary>
    /// <param name="text">The original generated text.</param>
    /// <param name="start">The opening delimiter offset.</param>
    /// <param name="end">The exclusive source bound.</param>
    /// <param name="open">The opening delimiter.</param>
    /// <param name="close">The closing delimiter.</param>
    /// <returns>The matching offset or minus one.</returns>
    private static int Close(string text, int start, int end, char open, char close)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = start; i < end; i++)
        {
            char current = text[i];
            if (quote != '\0')
            {
                if (current == '\\')
                    i++;
                else if (current == quote)
                    quote = '\0';
                continue;
            }
            if (current is '"' or '\'')
            {
                quote = current;
                continue;
            }
            if (current == '/' && i + 1 < end && text[i + 1] == '/')
            {
                i = text.IndexOf('\n', i, end - i);
                if (i < 0)
                    return -1;
                continue;
            }
            if (current == open)
                depth++;
            else if (current == close && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>Splits generated parameter or argument lists without splitting nested generic or invocation syntax.</summary>
    /// <param name="text">The original generated text.</param>
    /// <returns>The top-level items without surrounding whitespace.</returns>
    internal static string[] Split(string text) => Split(text, 0, text.Length);

    /// <summary>Copies individual top-level elements without first copying their containing list.</summary>
    /// <param name="text">The original generated text.</param>
    /// <param name="start">The inclusive list start.</param>
    /// <param name="length">The number of characters in the list.</param>
    /// <returns>The trimmed list elements.</returns>
    internal static string[] Split(string text, int start, int length)
    {
        int end = start + length;
        while (start < end && char.IsWhiteSpace(text[start]))
            start++;
        if (start == end)
            return Array.Empty<string>();
        if (text.IndexOf(',', start, end - start) < 0)
            return new[] { Trimmed(text, start, end - start, leading: false) };
        var parts = new List<string>();
        for (int i = start; i < end; i++)
        {
            char current = text[i];
            if (current is '(' or '[' or '<' or '{')
            {
                int close = Close(text, i, end, current, current == '(' ? ')' : current == '[' ? ']' : current == '<' ? '>' : '}');
                if (close >= 0)
                    i = close;
            }
            else if (current == ',')
            {
                parts.Add(Trimmed(text, start, i - start));
                start = i + 1;
            }
        }
        parts.Add(Trimmed(text, start, end - start));
        return parts.ToArray();
    }

    /// <summary>Copies a trimmed source range once, retaining the original string when possible.</summary>
    /// <param name="text">The original text.</param>
    /// <param name="start">The range start.</param>
    /// <param name="length">The range length.</param>
    /// <param name="leading">Whether leading whitespace is removed.</param>
    /// <returns>The selected text without trailing whitespace.</returns>
    internal static string Trimmed(string text, int start, int length, bool leading = true)
    {
        int end = start + length;
        if (leading)
            while (start < end && char.IsWhiteSpace(text[start]))
                start++;
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        return start == 0 && end == text.Length ? text : text.Substring(start, end - start);
    }

    /// <summary>Counts indentation without copying the non-whitespace suffix.</summary>
    /// <param name="text">The declaration text.</param>
    /// <returns>The leading whitespace length.</returns>
    private static int LeadingWhitespace(string text)
    {
        int index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    /// <summary>Reads the trailing declared parameter identifier.</summary>
    /// <param name="parameter">The generated parameter declaration.</param>
    /// <returns>The trailing parameter identifier.</returns>
    internal static string ParameterName(string parameter)
    {
        ReadOnlySpan<char> name = ParameterName(parameter.AsSpan());
        return name.Length == parameter.Length ? parameter : name.ToString();
    }

    /// <summary>Reads the trailing declared parameter identifier as a range of its declaration.</summary>
    /// <param name="parameter">The generated parameter declaration.</param>
    /// <returns>The trailing parameter identifier.</returns>
    private static ReadOnlySpan<char> ParameterName(ReadOnlySpan<char> parameter)
    {
        int end = parameter.IndexOf('=');
        if (end < 0)
            end = parameter.Length;
        while (end > 0 && char.IsWhiteSpace(parameter[end - 1]))
            end--;
        int start = end;
        while (start > 0 && (char.IsLetterOrDigit(parameter[start - 1]) || parameter[start - 1] is '_' or '@'))
            start--;
        return parameter.Slice(start, end - start);
    }

    /// <summary>Reads the source writer's class and static method boundaries.</summary>
    /// <param name="text">The original generated text.</param>
    /// <returns>The explicit static method contracts.</returns>
    internal static List<Method> ReadMethods(string text)
    {
        if (Captured.TryGetValue(text, out var captured))
            return captured;
        var methods = new List<Method>();
        ReadMethods(text, methods, null);
        return methods;
    }

    /// <summary>Collects only the boundaries of facade methods that publication moves.</summary>
    /// <param name="text">The assembled formatter file.</param>
    /// <returns>Convenience entry ranges in source order, or null for a conditional file or one without entries.</returns>
    internal static List<(int Start, int End)>? ReadApiRanges(string text)
    {
        if (text.IndexOf("#if", StringComparison.Ordinal) >= 0)
            return null;
        var ranges = new List<(int Start, int End)>();
        ReadMethods(text, null, ranges);
        return ranges.Count == 0 ? null : ranges;
    }

    /// <summary>Scans method boundaries for full binding or for publication ordering alone.</summary>
    /// <param name="text">The original generated text.</param>
    /// <param name="methods">Receives complete method contracts when requested.</param>
    /// <param name="apiRanges">Receives only movable convenience entry ranges when requested.</param>
    private static void ReadMethods(string text, List<Method>? methods, List<(int Start, int End)>? apiRanges)
    {
        var classes = new List<(int Start, int End, string Name)>();
        foreach (Match match in Classes.Matches(text))
        {
            int open = text.IndexOf('{', match.Index + match.Length);
            int end = open < 0 ? -1 : Close(text, open, '{', '}');
            if (end >= 0)
                classes.Add((match.Index, end, match.Groups[1].Value));
        }
        var scopes = new Stack<(int End, string Name)>();
        int classIndex = 0;
        foreach (Match match in Methods.Matches(text))
        {
            while (classIndex < classes.Count && classes[classIndex].Start < match.Index)
            {
                var scope = classes[classIndex++];
                while (scopes.Count != 0 && scopes.Peek().End <= scope.Start)
                    scopes.Pop();
                scopes.Push((scope.End, scope.Name));
            }
            while (scopes.Count != 0 && scopes.Peek().End <= match.Index)
                scopes.Pop();
            if (scopes.Count == 0)
                continue;
            string name = match.Groups["name"].Value;
            if (apiRanges != null && (scopes.Peek().Name != "LuminPackSerializer" || !PublicationOrder.IsApi(name)))
                continue;
            int position = match.Index + match.Length;
            int genericStart = 0, genericLength = 0;
            if (text[position] == '<')
            {
                int close = Close(text, position, '<', '>');
                if (close < 0)
                    continue;
                if (methods != null)
                {
                    genericStart = position + 1;
                    genericLength = close - genericStart;
                }
                position = close + 1;
            }
            int parameters = text.IndexOf('(', position);
            int parametersEnd = parameters < 0 ? -1 : Close(text, parameters, '(', ')');
            if (parametersEnd < 0)
                continue;
            int body = parametersEnd + 1;
            while (body < text.Length && text[body] != '{' && !(text[body] == '=' && body + 1 < text.Length && text[body + 1] == '>'))
                body++;
            if (body == text.Length)
                continue;
            bool expression = text[body] == '=';
            int end = expression ? text.IndexOf(';', body) : Close(text, body, '{', '}');
            if (end < 0)
                continue;
            int start = match.Index;
            while (start > 0)
            {
                int priorEnd = start - 1;
                if (text[priorEnd] == '\n')
                    priorEnd--;
                if (priorEnd >= 0 && text[priorEnd] == '\r')
                    priorEnd--;
                int priorStart = text.LastIndexOf('\n', Math.Max(0, priorEnd)) + 1;
                string prior = text.Substring(priorStart, Math.Max(0, priorEnd - priorStart + 1)).Trim();
                if (!prior.StartsWith("[", StringComparison.Ordinal) && !prior.StartsWith("///", StringComparison.Ordinal))
                    break;
                start = priorStart;
            }
            if (apiRanges != null)
            {
                apiRanges.Add((start, end + 1));
                continue;
            }
            string signature = text.Substring(match.Index, body - match.Index).TrimEnd();
            int contentStart = expression ? body + 2 : body + 1;
            methods!.Add(new Method(start, end + 1, match.Index, scopes.Peek().Name, name, Split(text, genericStart, genericLength),
                Split(text, parameters + 1, parametersEnd - parameters - 1), signature, match.Groups["indent"].Value,
                ForwardedCall(signature, text, contentStart, end - contentStart, expression)));
        }
    }

    private static readonly ConditionalWeakTable<string, List<Method>> Captured = new();

    /// <summary>Retains the explicit declaration offsets of a transformed writer contribution.</summary>
    /// <param name="methods">The explicit method contracts.</param>
    /// <param name="source">The completed source text.</param>
    internal static void Register(string source, List<Method> methods) => Captured.Add(source, methods);

    /// <summary>Captures declaration offsets while the source writer already knows every brace boundary.</summary>
    internal sealed class Capture
    {
        private readonly Stack<(int Depth, string Name)> _owners = new();
        private readonly List<Entry> _entries = new();
        private string? _pendingOwner;
        private Entry? _method;
        private int _attributeStart = -1;

        /// <summary>Records a writer line before it reaches the output buffer.</summary>
        /// <param name="depth">The current declaration nesting depth.</param>
        /// <param name="offset">The current output character count.</param>
        /// <param name="text">The original generated text.</param>
        internal void Line(string text, int offset, int depth)
        {
            int start = offset + depth * 4;
            if (text == "{")
            {
                if (_pendingOwner != null)
                {
                    _owners.Push((depth, _pendingOwner));
                    _pendingOwner = null;
                    _attributeStart = -1;
                }
                else if (_method != null && _method.BodyStart < 0)
                {
                    _method.SignatureEnd = start;
                    _method.BodyStart = start + 1;
                    _method.Depth = depth;
                }
                return;
            }
            if (text.StartsWith("}", StringComparison.Ordinal))
            {
                if (_method != null && _method.BodyStart >= 0 && _method.Depth == depth)
                {
                    _method.BodyEnd = start;
                    _method.End = start + text.Length;
                    _entries.Add(_method);
                    _method = null;
                }
                if (_owners.Count > 0 && _owners.Peek().Depth == depth)
                    _owners.Pop();
                _attributeStart = -1;
                return;
            }
            if (_method?.BodyStart >= 0)
                return;
            int declaration = text.IndexOf(" class ", StringComparison.Ordinal);
            if (declaration < 0)
                declaration = text.IndexOf(" struct ", StringComparison.Ordinal);
            if (declaration < 0)
                declaration = text.IndexOf(" interface ", StringComparison.Ordinal);
            // A constraint clause such as "where T : struct where U : ..." names a kind, not a declaration.
            if (declaration >= 0 && text.IndexOf('(') < 0 && !text.StartsWith("where ", StringComparison.Ordinal))
            {
                string tail = text.Substring(text.IndexOf(' ', declaration + 1) + 1);
                int end = 0;
                while (end < tail.Length && (char.IsLetterOrDigit(tail[end]) || tail[end] == '_'))
                    end++;
                _pendingOwner = tail.Substring(0, end);
                return;
            }
            if (_method == null && (text.StartsWith("[", StringComparison.Ordinal) || text.StartsWith("///", StringComparison.Ordinal)))
            {
                if (_attributeStart < 0)
                    _attributeStart = offset;
                return;
            }
            if (_method == null && _owners.Count > 0 && text.Contains(" static ") && text.IndexOf('(') >= 0 &&
                (text.IndexOf('=') < 0 || text.IndexOf('=') > text.IndexOf('(')))
            {
                _method = new Entry { Start = _attributeStart < 0 ? offset : _attributeStart, SignatureStart = offset, Owner = _owners.Peek().Name };
                _attributeStart = -1;
            }
            if (_method == null)
            {
                _attributeStart = -1;
                return;
            }
            int arrow = text.IndexOf("=>", StringComparison.Ordinal);
            if (arrow >= 0 && text.TrimEnd().EndsWith(";", StringComparison.Ordinal))
            {
                _method.SignatureEnd = start + arrow;
                _method.BodyStart = start + arrow + 2;
                _method.BodyEnd = start + text.LastIndexOf(';');
                _method.End = start + text.Length;
                _method.Expression = true;
                _entries.Add(_method);
                _method = null;
            }
        }

        /// <summary>Publishes declaration metadata for the exact completed string instance.</summary>
        /// <param name="header">The file-header character count.</param>
        /// <param name="source">The completed source text.</param>
        internal void Complete(string source, int header)
        {
            var methods = new List<Method>(_entries.Count);
            foreach (Entry entry in _entries)
            {
                string signature = Trimmed(source, header + entry.SignatureStart, entry.SignatureEnd - entry.SignatureStart, leading: false);
                int parametersOpen = signature.IndexOf('(');
                if (parametersOpen < 0)
                    continue;
                int nameEnd = parametersOpen;
                while (nameEnd > 0 && char.IsWhiteSpace(signature[nameEnd - 1]))
                    nameEnd--;
                int genericStart = 0, genericLength = 0;
                if (nameEnd > 0 && signature[nameEnd - 1] == '>')
                {
                    int depth = 1, open = nameEnd - 2;
                    while (open >= 0 && depth != 0)
                    {
                        if (signature[open] == '>')
                            depth++;
                        else if (signature[open] == '<')
                            depth--;
                        if (depth != 0)
                            open--;
                    }
                    if (open < 0)
                        continue;
                    genericStart = open + 1;
                    genericLength = nameEnd - genericStart - 1;
                    nameEnd = open;
                    while (nameEnd > 0 && char.IsWhiteSpace(signature[nameEnd - 1]))
                        nameEnd--;
                }
                int nameStart = nameEnd;
                while (nameStart > 0 && (char.IsLetterOrDigit(signature[nameStart - 1]) || signature[nameStart - 1] is '_' or '@'))
                    nameStart--;
                if (nameEnd == nameStart)
                    continue;
                string name = signature.Substring(nameStart, nameEnd - nameStart);
                int position = parametersOpen;
                int parameters = signature.IndexOf('(', position);
                int parametersEnd = Close(signature, parameters, '(', ')');
                if (parametersEnd < 0)
                    continue;
                methods.Add(new Method(header + entry.Start, header + entry.End, header + entry.SignatureStart, entry.Owner,
                    name, Split(signature, genericStart, genericLength), Split(signature, parameters + 1, parametersEnd - parameters - 1),
                    signature, signature.Substring(0, LeadingWhitespace(signature)),
                    ForwardedCall(signature, source, header + entry.BodyStart, entry.BodyEnd - entry.BodyStart, entry.Expression)));
            }
            Captured.Add(source, methods);
        }

        private sealed class Entry
        {
            internal int Start, End, SignatureStart, SignatureEnd, BodyStart = -1, BodyEnd, Depth;
            internal string Owner = string.Empty;
            internal bool Expression;
        }
    }

    /// <summary>Reads a complete generated invocation expression.</summary>
    /// <param name="text">The original generated text.</param>
    /// <returns>The invocation contract, or null for a different expression.</returns>
    internal static Call? ReadCall(string text) => ReadCall(text, 0, text.Length);

    /// <summary>Reads a complete invocation directly from its source range.</summary>
    /// <param name="source">The original generated text.</param>
    /// <param name="start">The inclusive invocation start.</param>
    /// <param name="length">The number of characters in the invocation range.</param>
    /// <returns>The invocation contract, or null for a different expression.</returns>
    private static Call? ReadCall(string source, int start, int length)
    {
        int end = start + length;
        while (start < end && char.IsWhiteSpace(source[start]))
            start++;
        while (end > start && char.IsWhiteSpace(source[end - 1]))
            end--;
        while (end > start && source[end - 1] == ';')
            end--;
        while (end > start && char.IsWhiteSpace(source[end - 1]))
            end--;
        int position = start;
        while (true)
        {
            while (position < end && (char.IsLetterOrDigit(source[position]) || source[position] is '_' or '@' or '.' or ':'))
                position++;
            // A closed generic owner, such as Owner<int>.Write, continues the target after its type arguments.
            if (position == start || position == end || source[position] != '<')
                break;
            int closeType = Close(source, position, end, '<', '>');
            if (closeType < 0 || closeType + 1 >= end || source[closeType + 1] != '.')
                break;
            position = closeType + 2;
        }
        if (position == start)
            return null;
        int targetEnd = position;
        while (position < end && char.IsWhiteSpace(source[position]))
            position++;
        int genericStart = 0, genericLength = 0;
        if (position < end && source[position] == '<')
        {
            int close = Close(source, position, end, '<', '>');
            if (close < 0)
                return null;
            genericStart = position + 1;
            genericLength = close - genericStart;
            position = close + 1;
        }
        while (position < end && char.IsWhiteSpace(source[position]))
            position++;
        if (position == end || source[position] != '(')
            return null;
        int closeCall = Close(source, position, end, '(', ')');
        if (closeCall != end - 1)
            return null;
        return new Call(source.Substring(start, targetEnd - start), Split(source, genericStart, genericLength),
            Split(source, position + 1, closeCall - position - 1));
    }

    /// <summary>Reads a forwarding call only when the method can be a void adapter.</summary>
    /// <param name="signature">The generated method signature.</param>
    /// <param name="source">The generated file.</param>
    /// <param name="start">The beginning of the body or expression.</param>
    /// <param name="length">The length of the body or expression.</param>
    /// <param name="expression">Whether the method uses an expression body.</param>
    /// <returns>The forwarding call if the complete body is one invocation.</returns>
    private static Call? ForwardedCall(string signature, string source, int start, int length, bool expression)
    {
        if (!signature.Contains(" void "))
            return null;
        if (!expression)
        {
            int first = source.IndexOf(';', start, length);
            if (first >= 0 && source.IndexOf(';', first + 1, start + length - first - 1) >= 0)
                return null;
        }
        return ReadCall(source, start, length);
    }

    /// <summary>Keeps a forwarding call only when each parameter occurs once in it.</summary>
    /// <param name="parameters">The method parameter declarations.</param>
    /// <param name="forward">The optional forwarding call.</param>
    /// <returns>The forwarding call that met the parameter rule, or null.</returns>
    private static Call? SingleUseForward(string[] parameters, Call? forward)
    {
        if (forward == null)
            return null;

        // Parentheses and argument separators delimit identifiers in the emitted call.
        foreach (string parameter in parameters)
        {
            ReadOnlySpan<char> name = ParameterName(parameter.AsSpan());
            int count = Occurrences(forward.Target, name);
            foreach (string argument in forward.Arguments)
            {
                count += Occurrences(argument, name);
                if (count > 1)
                    break;
            }
            if (count != 1)
                return null;
        }
        return forward;
    }

    /// <summary>Counts parameter references without treating member names as parameters.</summary>
    /// <param name="name">The declared parameter name.</param>
    /// <param name="text">The original generated text.</param>
    /// <returns>The number of standalone parameter references.</returns>
    private static int Occurrences(string text, ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
            return 0;
        int count = 0, position = 0, match;
        while ((match = text.AsSpan(position).IndexOf(name)) >= 0)
        {
            position += match;
            int end = position + name.Length;
            if ((position == 0 || !(char.IsLetterOrDigit(text[position - 1]) || text[position - 1] is '_' or '.' or ':')) &&
                (end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] == '_')))
                count++;
            position = end;
        }
        return count;
    }

    /// <summary>A source-writer method boundary and its explicit operation contract.</summary>
    internal sealed class Method
    {
        internal readonly int Start, End, SignatureStart;
        internal readonly string Owner, Name, Signature, Indent;
        internal readonly string[] Generics, Parameters;
        internal readonly bool Json;

        /// <summary>A forwarding call that uses every declaration parameter once.</summary>
        internal readonly Call? Forward;

        /// <summary>Captures a generated method without syntax trees or symbols.</summary>
        /// <param name="forward">The optional forwarding call.</param>
        /// <param name="end">The exclusive character offset.</param>
        /// <param name="generic">The generic parameter text.</param>
        /// <param name="indent">The declaration indentation.</param>
        /// <param name="name">The unqualified method name.</param>
        /// <param name="owner">The declaring static container.</param>
        /// <param name="parameters">The method parameter text.</param>
        /// <param name="signature">The unchanged method signature.</param>
        /// <param name="signatureStart">The start of the method signature.</param>
        /// <param name="start">The inclusive character offset.</param>
        internal Method(int start, int end, int signatureStart, string owner, string name, string[] generic, string[] parameters,
            string signature, string indent, Call? forward)
        {
            Start = start;
            End = end;
            SignatureStart = signatureStart;
            Owner = owner;
            Name = name;
            Signature = signature;
            Forward = SingleUseForward(parameters, forward);
            Indent = indent;
            Generics = generic;
            Parameters = parameters;
            // Only the operation prefix names the format; a payload name after the separator may itself contain "Json".
            int separator = name.IndexOf('_');
            Json = name.IndexOf("Json", 0, separator < 0 ? name.Length : separator, StringComparison.Ordinal) >= 0 ||
                (Parameters.Length != 0 && Parameters[0].Contains("LuminPackJson"));
        }
    }

    /// <summary>The explicit static target and arguments of an invocation.</summary>
    internal sealed class Call
    {
        internal readonly string Target;
        internal readonly string[] Generics, Arguments;

        /// <summary>Captures an invocation selected by the emitter.</summary>
        /// <param name="arguments">The explicit call arguments.</param>
        /// <param name="generics">The explicit generic arguments.</param>
        /// <param name="target">The qualified static call target.</param>
        internal Call(string target, string[] generics, string[] arguments)
        {
            Target = target;
            Generics = generics;
            Arguments = arguments;
        }
    }
}
