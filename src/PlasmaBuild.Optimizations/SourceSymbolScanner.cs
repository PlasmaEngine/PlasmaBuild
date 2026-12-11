// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;

namespace PlasmaBuild.Optimizations;

/// <summary>
/// A name a source file defines with internal linkage at namespace scope: a <c>static</c> function or variable, a
/// namespace-scope <c>const</c>/<c>constexpr</c> variable, or anything defined in an anonymous namespace.
/// </summary>
/// <param name="Key">The name qualified by its enclosing named namespaces, such as <c>app::detail::s_Mutex</c>.</param>
/// <param name="Name">The unqualified name.</param>
/// <param name="Kind">function, variable, constant or type.</param>
/// <param name="Line">The 1-based line of the definition.</param>
/// <param name="Parameters">A function's normalized parameter list (overloads with different lists can coexist).</param>
public sealed record FileLocalDefinition(string Key, string Name, string Kind, int Line, string? Parameters = null);

/// <summary>
/// What one source file does with one macro.
/// </summary>
/// <param name="Name">The macro name.</param>
/// <param name="FirstDefinitionLine">The line of the first unguarded <c>#define</c>, or 0 when there is none.</param>
/// <param name="FirstDefinitionBody">The normalized parameters and body of that first definition.</param>
/// <param name="UndefinedFirst">Whether the file <c>#undef</c>s the macro before it first defines it.</param>
/// <param name="LeakingDefinitionLine">The line of the definition still active at the end of the file, or 0.</param>
/// <param name="LeakingDefinitionBody">The normalized parameters and body of the definition still active at the end.</param>
public sealed record MacroUsage(
    string Name,
    int FirstDefinitionLine,
    string? FirstDefinitionBody,
    bool UndefinedFirst,
    int LeakingDefinitionLine,
    string? LeakingDefinitionBody);

/// <summary>
/// The file-local names and macros of one source file.
/// </summary>
public sealed record SourceSymbols(IReadOnlyList<FileLocalDefinition> Definitions, IReadOnlyList<MacroUsage> Macros);

/// <summary>
/// A lexical (not semantic) scan of a C or C++ source for the names that clash when several sources are compiled
/// as one unity translation unit. It skips comments, literals, function and class bodies, and does not follow
/// includes or evaluate conditional compilation, so it is a heuristic: it finds the usual clashes cheaply, and
/// may miss names hidden behind macros.
/// </summary>
public static class SourceSymbolScanner
{
    private static readonly HashSet<string> SkippedDeclarationKeywords = new(StringComparer.Ordinal)
    {
        "using", "typedef", "friend", "namespace", "static_assert", "extern", "template", "class", "struct",
        "union", "enum", "concept", "export", "module", "import", "return"
    };

    private static readonly HashSet<string> ClassKeys = new(StringComparer.Ordinal) { "class", "struct", "union", "enum" };

    private static readonly HashSet<string> BuiltInTypeNames = new(StringComparer.Ordinal)
    {
        "void", "bool", "char", "wchar_t", "char8_t", "char16_t", "char32_t", "short", "int", "long", "float",
        "double", "signed", "unsigned", "auto"
    };

    // Stand-ins for skipped brace contents, so a statement still reads "Type name {init};" or "struct X {body} name;".
    private const string InitializerPlaceholder = "{init}";
    private const string ClassBodyPlaceholder = "{class}";

    /// <summary>
    /// Scans source text.
    /// </summary>
    public static SourceSymbols Scan(string text)
    {
        var code = StripCommentsAndLiterals(text);
        var macros = ScanDirectives(code, out var withoutDirectives);
        var tokens = Tokenize(withoutDirectives);
        var definitions = new DeclarationParser(tokens).Parse();
        return new SourceSymbols(definitions, macros);
    }

    /// <summary>
    /// Replaces comments with spaces, and the contents of string and character literals with spaces, keeping every
    /// newline so line numbers stay the same.
    /// </summary>
    internal static string StripCommentsAndLiterals(string text)
    {
        var result = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';
            if (character == '/' && next == '/')
            {
                // A line comment continues over a backslash-newline.
                while (index < text.Length && text[index] != '\n')
                {
                    if (text[index] == '\\' && index + 1 < text.Length && text[index + 1] is '\n' or '\r')
                    {
                        index++;
                        if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                        result.Append('\n');
                        index++;
                        continue;
                    }

                    result.Append(' ');
                    index++;
                }
            }
            else if (character == '/' && next == '*')
            {
                result.Append("  ");
                index += 2;
                while (index < text.Length && !(text[index] == '*' && index + 1 < text.Length && text[index + 1] == '/'))
                {
                    result.Append(text[index] == '\n' ? '\n' : ' ');
                    index++;
                }

                if (index < text.Length)
                {
                    result.Append("  ");
                    index += 2;
                }
            }
            else if (character == '"' && IsRawStringPrefix(text, index))
            {
                index = CopyRawString(text, index, result);
            }
            else if (character is '"' or '\'' && !IsDigitSeparator(text, index))
            {
                result.Append(character);
                index++;
                while (index < text.Length && text[index] != character && text[index] != '\n')
                {
                    if (text[index] == '\\' && index + 1 < text.Length)
                    {
                        result.Append(' ');
                        index++;
                    }

                    result.Append(text[index] == '\n' ? '\n' : ' ');
                    index++;
                }

                if (index < text.Length && text[index] == character)
                {
                    result.Append(character);
                    index++;
                }
            }
            else
            {
                result.Append(character);
                index++;
            }
        }

        return result.ToString();
    }

    private static bool IsDigitSeparator(string text, int index) =>
        text[index] == '\'' && index > 0 && char.IsAsciiHexDigit(text[index - 1]) &&
        index + 1 < text.Length && char.IsAsciiHexDigit(text[index + 1]);

    private static bool IsRawStringPrefix(string text, int quoteIndex)
    {
        if (quoteIndex == 0 || text[quoteIndex - 1] != 'R')
        {
            return false;
        }

        // R"( or u8R"( and so on; the R must start an identifier-like prefix, not end one such as FOOR".
        var start = quoteIndex - 1;
        while (start > 0 && char.IsAsciiLetterOrDigit(text[start - 1]))
        {
            start--;
        }

        var prefix = text[start..quoteIndex];
        return prefix is "R" or "u8R" or "uR" or "UR" or "LR";
    }

    private static int CopyRawString(string text, int quoteIndex, StringBuilder result)
    {
        var open = text.IndexOf('(', quoteIndex);
        if (open < 0 || open - quoteIndex > 17)
        {
            result.Append('"');
            return quoteIndex + 1;
        }

        var terminator = ")" + text[(quoteIndex + 1)..open] + "\"";
        var close = text.IndexOf(terminator, open, StringComparison.Ordinal);
        var end = close < 0 ? text.Length : close + terminator.Length;
        result.Append('"');
        for (var index = quoteIndex + 1; index < end - 1; index++)
        {
            result.Append(text[index] == '\n' ? '\n' : ' ');
        }

        result.Append('"');
        return end;
    }

    /// <summary>
    /// Reads the preprocessor directives for macro definitions, and returns the code with directives blanked out.
    /// </summary>
    private static List<MacroUsage> ScanDirectives(string code, out string withoutDirectives)
    {
        var lines = code.Split('\n');
        var usages = new Dictionary<string, MacroState>(StringComparer.Ordinal);
        var order = new List<string>();
        string? guardedName = null;

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var trimmed = lines[lineIndex].TrimStart();
            if (!trimmed.StartsWith('#'))
            {
                continue;
            }

            // Join backslash-continued lines into one directive and blank them out of the code.
            var directive = new StringBuilder();
            var firstLine = lineIndex;
            while (true)
            {
                var line = lines[lineIndex].TrimEnd('\r');
                var continued = line.EndsWith('\\');
                directive.Append(continued ? line[..^1] : line).Append(' ');
                lines[lineIndex] = new string(' ', lines[lineIndex].Length);
                if (!continued || lineIndex + 1 >= lines.Length)
                {
                    break;
                }

                lineIndex++;
            }

            var text = directive.ToString().Trim()[1..].TrimStart();
            var keyword = ReadIdentifier(text, 0);
            var rest = text[keyword.Length..];
            var previousGuard = guardedName;
            guardedName = null;
            switch (keyword)
            {
                case "ifndef":
                    guardedName = ReadIdentifier(rest.TrimStart(), 0);
                    break;
                case "if":
                {
                    var condition = rest.Replace(" ", "", StringComparison.Ordinal);
                    if (condition.StartsWith("!defined(", StringComparison.Ordinal))
                    {
                        guardedName = ReadIdentifier(condition, "!defined(".Length);
                    }
                    else if (condition.StartsWith("!defined", StringComparison.Ordinal))
                    {
                        guardedName = ReadIdentifier(condition, "!defined".Length);
                    }

                    break;
                }
                case "define":
                {
                    var definition = rest.TrimStart();
                    var name = ReadIdentifier(definition, 0);
                    if (name.Length == 0)
                    {
                        break;
                    }

                    var state = GetState(name);
                    // "#ifndef X / #define X ..." only defines X when nothing did before: it never redefines.
                    if (string.Equals(previousGuard, name, StringComparison.Ordinal))
                    {
                        state.Leaking = false;
                        break;
                    }

                    var body = NormalizeBody(definition[name.Length..]);
                    if (state.FirstDefinitionLine == 0)
                    {
                        state.FirstDefinitionLine = firstLine + 1;
                        state.FirstDefinitionBody = body;
                    }

                    state.Leaking = true;
                    state.LeakingLine = firstLine + 1;
                    state.LeakingBody = body;
                    break;
                }
                case "undef":
                {
                    var name = ReadIdentifier(rest.TrimStart(), 0);
                    if (name.Length == 0)
                    {
                        break;
                    }

                    var state = GetState(name);
                    if (state.FirstDefinitionLine == 0)
                    {
                        state.UndefinedFirst = true;
                    }

                    state.Leaking = false;
                    break;
                }
            }
        }

        withoutDirectives = string.Join('\n', lines);
        return order.Select(name => usages[name])
            .Select(state => new MacroUsage(
                state.Name,
                state.FirstDefinitionLine,
                state.FirstDefinitionBody,
                state.UndefinedFirst,
                state.Leaking ? state.LeakingLine : 0,
                state.Leaking ? state.LeakingBody : null))
            .ToList();

        MacroState GetState(string name)
        {
            if (!usages.TryGetValue(name, out var state))
            {
                usages[name] = state = new MacroState(name);
                order.Add(name);
            }

            return state;
        }
    }

    private static string NormalizeBody(string body) =>
        string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string ReadIdentifier(string text, int start)
    {
        var end = start;
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
        {
            end++;
        }

        return end > start && !char.IsAsciiDigit(text[start]) ? text[start..end] : string.Empty;
    }

    internal readonly record struct Token(string Text, int Line, bool IsIdentifier, bool IsLiteral);

    internal static List<Token> Tokenize(string code)
    {
        var tokens = new List<Token>();
        var line = 1;
        var index = 0;
        while (index < code.Length)
        {
            var character = code[index];
            if (character == '\n')
            {
                line++;
                index++;
            }
            else if (char.IsWhiteSpace(character))
            {
                index++;
            }
            else if (char.IsAsciiLetter(character) || character == '_' || character > 127)
            {
                var start = index;
                while (index < code.Length && (char.IsAsciiLetterOrDigit(code[index]) || code[index] == '_' || code[index] > 127))
                {
                    index++;
                }

                // A literal prefix such as u8"..." or L'x' belongs to the literal.
                if (index < code.Length && code[index] is '"' or '\'' && code[start..index] is "L" or "u" or "U" or "u8" or "R" or "LR" or "uR" or "UR" or "u8R")
                {
                    continue;
                }

                tokens.Add(new Token(code[start..index], line, true, false));
            }
            else if (char.IsAsciiDigit(character) || (character == '.' && index + 1 < code.Length && char.IsAsciiDigit(code[index + 1])))
            {
                var start = index;
                while (index < code.Length && (char.IsAsciiLetterOrDigit(code[index]) || code[index] is '.' or '\'' or '_' ||
                       (code[index] is '+' or '-' && code[index - 1] is 'e' or 'E' or 'p' or 'P')))
                {
                    index++;
                }

                tokens.Add(new Token(code[start..index], line, false, true));
            }
            else if (character is '"' or '\'')
            {
                var start = index++;
                while (index < code.Length && code[index] != character && code[index] != '\n')
                {
                    index++;
                }

                if (index < code.Length && code[index] == character)
                {
                    index++;
                }

                tokens.Add(new Token(code[start..index], line, false, true));
            }
            else if (character == ':' && index + 1 < code.Length && code[index + 1] == ':')
            {
                tokens.Add(new Token("::", line, false, false));
                index += 2;
            }
            else
            {
                tokens.Add(new Token(character.ToString(), line, false, false));
                index++;
            }
        }

        return tokens;
    }

    private sealed class MacroState(string name)
    {
        public string Name { get; } = name;
        public int FirstDefinitionLine { get; set; }
        public string? FirstDefinitionBody { get; set; }
        public bool UndefinedFirst { get; set; }
        public bool Leaking { get; set; }
        public int LeakingLine { get; set; }
        public string? LeakingBody { get; set; }
    }

    /// <summary>
    /// Walks namespace-scope declarations. Function, class and initializer bodies are skipped as balanced braces,
    /// so only namespaces and linkage blocks are ever open scopes.
    /// </summary>
    private sealed class DeclarationParser(List<Token> tokens)
    {
        private readonly List<FileLocalDefinition> _definitions = [];
        // Each open scope: the named namespace it adds (null for an anonymous namespace or linkage block) and
        // whether it is anonymous.
        private readonly List<(string? Name, bool Anonymous)> _scopes = [];
        private int _position;

        public List<FileLocalDefinition> Parse()
        {
            var statement = new List<Token>();
            while (_position < tokens.Count)
            {
                var token = tokens[_position];
                switch (token.Text)
                {
                    case ";":
                        ProcessDeclaration(statement);
                        statement.Clear();
                        _position++;
                        break;
                    case "{":
                        if (OpenBrace(statement))
                        {
                            statement.Clear();
                        }

                        break;
                    case "}":
                        // The end of a namespace or linkage block.
                        if (_scopes.Count > 0)
                        {
                            _scopes.RemoveAt(_scopes.Count - 1);
                        }

                        statement.Clear();
                        _position++;
                        break;
                    default:
                        statement.Add(token);
                        _position++;
                        break;
                }
            }

            return _definitions;
        }

        private bool InAnonymousNamespace => _scopes.Any(scope => scope.Anonymous);

        private string Qualify(string name)
        {
            var namespaces = _scopes.Where(scope => scope.Name != null).Select(scope => scope.Name!);
            return string.Join("::", namespaces.Append(name));
        }

        /// <summary>
        /// Handles a <c>{</c> at namespace scope. Returns whether the statement is complete (a namespace, block
        /// or function body); otherwise (an initializer or a class body followed by declarators) the statement
        /// continues to its <c>;</c>.
        /// </summary>
        private bool OpenBrace(List<Token> statement)
        {
            var body = StripPrefix(statement);
            if (body.Count > 0 && body[0].Text == "namespace" || (body.Count > 1 && body[0].Text == "inline" && body[1].Text == "namespace"))
            {
                var names = body.SkipWhile(token => token.Text != "namespace").Skip(1)
                    .Where(token => token.IsIdentifier && token.Text != "inline").Select(token => token.Text).ToList();
                if (names.Count == 0)
                {
                    _scopes.Add((null, true));
                }
                else
                {
                    _scopes.Add((string.Join("::", names), false));
                }

                _position++;
                return true;
            }

            if (body.Count > 0 && body[0].Text == "extern" && body.Skip(1).Any(token => token.IsLiteral))
            {
                _scopes.Add((null, false));
                _position++;
                return true;
            }

            var equals = IndexAtDepthZero(statement, "=");
            if (equals >= 0)
            {
                // An initializer: "static const Table s_table[] = { ... };".
                SkipBalancedBraces();
                statement.Add(new Token(InitializerPlaceholder, tokens[_position - 1].Line, false, true));
                return false;
            }

            var classKey = body.FindIndex(token => ClassKeys.Contains(token.Text));
            var parenthesis = IndexAtDepthZero(body, "(");
            if (classKey >= 0 && (parenthesis < 0 || classKey < parenthesis))
            {
                // A class body, possibly followed by declarators: "static struct Foo { ... } s_foo;".
                var name = body.Skip(classKey + 1)
                    .Where(token => token.IsIdentifier && token.Text is not ("class" or "struct" or "final" or "alignas"))
                    .Select(token => token.Text).FirstOrDefault();
                if (name != null && InAnonymousNamespace && !body.Any(token => token.Text == "::"))
                {
                    AddDefinition(name, "type", body[classKey].Line);
                }

                SkipBalancedBraces();
                statement.Add(new Token(ClassBodyPlaceholder, tokens[_position - 1].Line, false, false));
                return false;
            }

            if (parenthesis < 0 && body.Count >= 2 && body[^1].IsIdentifier)
            {
                // Brace initialization: "static Foo s_foo{1};".
                SkipBalancedBraces();
                statement.Add(new Token(InitializerPlaceholder, tokens[_position - 1].Line, false, true));
                return false;
            }

            if (parenthesis > 0)
            {
                AddFunctionDefinition(body, parenthesis);
            }

            SkipBalancedBraces();
            return true;
        }

        private void AddFunctionDefinition(List<Token> body, int parenthesis)
        {
            var nameIndex = parenthesis - 1;
            var name = body[nameIndex].Text;
            if (nameIndex > 0 && body[nameIndex - 1].Text == "operator")
            {
                return;
            }

            if (!body[nameIndex].IsIdentifier || nameIndex == 0 || body[nameIndex - 1].Text == "::" ||
                body.Take(nameIndex).Any(token => token.Text == "~"))
            {
                return;
            }

            var isStatic = body.Take(nameIndex).Any(token => token.Text == "static");
            if (!isStatic && !InAnonymousNamespace)
            {
                return;
            }

            var close = FindClosingParenthesis(body, parenthesis);
            var parameterTokens = body.Skip(parenthesis + 1).Take(close - parenthesis - 1).ToList();
            AddDefinition(name, "function", body[nameIndex].Line, NormalizeParameters(parameterTokens));
        }

        /// <summary>
        /// The parameter types of a function, without parameter names or default arguments, so two definitions
        /// with the same signature compare equal: <c>(const Foo&amp; a, int b = 1)</c> becomes <c>const Foo &amp;,int</c>.
        /// </summary>
        private static string NormalizeParameters(List<Token> parameterTokens)
        {
            var parameters = new List<string>();
            foreach (var parameter in SplitAtDepthZero(parameterTokens, 0, ","))
            {
                var tokens = parameter.TakeWhile(token => token.Text != "=")
                    .Where(token => token.IsIdentifier || token.Text is "*" or "&" or "::" or "<" or ">" or "[" or "]" or "...")
                    .Select(token => token.Text)
                    .ToList();
                var arrayStart = tokens.IndexOf("[");
                var nameIndex = (arrayStart >= 0 ? arrayStart : tokens.Count) - 1;
                if (nameIndex > 0 && IsParameterName(tokens, nameIndex))
                {
                    tokens.RemoveAt(nameIndex);
                }

                parameters.Add(string.Join(' ', tokens));
            }

            // "(void)" declares no parameters.
            return parameters is ["void"] ? string.Empty : string.Join(',', parameters);
        }

        private static bool IsParameterName(List<string> tokens, int index)
        {
            var candidate = tokens[index];
            if (BuiltInTypeNames.Contains(candidate) || candidate is "const" or "volatile" || !char.IsAsciiLetter(candidate[0]) && candidate[0] != '_')
            {
                return false;
            }

            // A name follows a type: an identifier, or a pointer or reference declarator.
            var previous = tokens[index - 1];
            return previous is "*" or "&" or ">" || (char.IsAsciiLetter(previous[0]) || previous[0] == '_') && previous != "::";
        }

        private void ProcessDeclaration(List<Token> statement)
        {
            var body = StripPrefix(statement);
            if (body.Count < 2 || SkippedDeclarationKeywords.Contains(body[0].Text) ||
                body.Any(token => token.Text is "extern" or "typedef" or "using" or "friend" or "operator"))
            {
                // A class definition followed by declarators: "struct Foo { ... } s_foo;".
                if (body.Count > 0 && ClassKeys.Contains(body[0].Text))
                {
                    var braces = body.FindIndex(token => token.Text == ClassBodyPlaceholder);
                    if (braces >= 0 && braces + 1 < body.Count)
                    {
                        AddVariables(body, braces + 1, isStatic: InAnonymousNamespace, isConstant: false);
                    }
                }

                return;
            }

            var isStatic = body.Any(token => token.Text == "static") || InAnonymousNamespace;
            var isConstant = !body.Any(token => token.Text == "inline") &&
                             body.Any(token => token.Text is "const" or "constexpr" or "constinit");
            if (!isStatic && !isConstant)
            {
                return;
            }

            var classBody = body.FindIndex(token => token.Text == ClassBodyPlaceholder);
            AddVariables(body, classBody >= 0 ? classBody + 1 : 0, isStatic, isConstant);
        }

        /// <summary>
        /// Records the variables a declaration defines. Function declarations (prototypes) define nothing.
        /// </summary>
        private void AddVariables(List<Token> body, int start, bool isStatic, bool isConstant)
        {
            var declarators = SplitAtDepthZero(body, start, ",");
            for (var index = 0; index < declarators.Count; index++)
            {
                var declarator = declarators[index];
                var end = declarator.FindIndex(token => token.Text is "=" or "[" or ":" or InitializerPlaceholder);
                var parenthesis = IndexAtDepthZero(declarator, "(");
                if (parenthesis >= 0 && (end < 0 || parenthesis < end))
                {
                    // "Type name(args)" is a prototype unless its arguments are literals (direct initialization).
                    var close = FindClosingParenthesis(declarator, parenthesis);
                    var arguments = declarator.Skip(parenthesis + 1).Take(close - parenthesis - 1).ToList();
                    if (arguments.Count == 0 || !arguments.Any(token => token.IsLiteral) ||
                        declarator.Skip(parenthesis + 1).Take(1).Any(token => token.Text is "*" or "&"))
                    {
                        continue;
                    }

                    end = parenthesis;
                }

                end = end < 0 ? declarator.Count : end;
                var nameIndex = end - 1;
                while (nameIndex >= 0 && !declarator[nameIndex].IsIdentifier)
                {
                    nameIndex--;
                }

                // The first declarator needs a type before its name; a lone identifier is a macro use.
                if (nameIndex < 0 || (index == 0 && nameIndex == 0 && start == 0) ||
                    (nameIndex > 0 && declarator[nameIndex - 1].Text == "::"))
                {
                    continue;
                }

                var declaratorIsConstant = isConstant && IsTopLevelConstant(declarators[0], declarator, nameIndex, index == 0);
                if (!isStatic && !declaratorIsConstant)
                {
                    continue;
                }

                AddDefinition(declarator[nameIndex].Text, isStatic ? "variable" : "constant", declarator[nameIndex].Line);
            }
        }

        /// <summary>
        /// Whether a declarator's object itself is const (internal linkage) rather than what it points to:
        /// <c>const char* const s</c> and <c>constexpr int k</c> are, <c>const char* s</c> is not.
        /// </summary>
        private static bool IsTopLevelConstant(List<Token> first, List<Token> declarator, int nameIndex, bool isFirst)
        {
            if (first.Any(token => token.Text is "constexpr" or "constinit"))
            {
                return true;
            }

            if (nameIndex > 0 && declarator[nameIndex - 1].Text == "const")
            {
                return true;
            }

            // A pointer or reference declarator is const only when "const" directly precedes its name (above).
            if (declarator.Take(nameIndex).Any(token => token.Text is "*" or "&"))
            {
                return false;
            }

            var specifiers = isFirst ? declarator.Take(nameIndex) : first.TakeWhile(token => token.Text is not ("*" or "&" or "=" or "(" or "["));
            return specifiers.Any(token => token.Text == "const");
        }

        private void AddDefinition(string name, string kind, int line, string? parameters = null)
        {
            _definitions.Add(new FileLocalDefinition(Qualify(name), name, kind, line, parameters));
        }

        /// <summary>
        /// Removes <c>template&lt;...&gt;</c> heads, attributes and declaration specifiers that do not affect the name.
        /// </summary>
        private static List<Token> StripPrefix(List<Token> statement)
        {
            var result = new List<Token>(statement.Count);
            for (var index = 0; index < statement.Count; index++)
            {
                var token = statement[index];
                if (token.Text == "template" && index + 1 < statement.Count && statement[index + 1].Text == "<")
                {
                    index = SkipAngles(statement, index + 1);
                    continue;
                }

                if (token.Text == "[" && index + 1 < statement.Count && statement[index + 1].Text == "[")
                {
                    var depth = 0;
                    for (; index < statement.Count; index++)
                    {
                        if (statement[index].Text == "[") depth++;
                        else if (statement[index].Text == "]" && --depth == 0) break;
                    }

                    continue;
                }

                if (token.Text is "alignas" or "__declspec" or "__attribute__" && index + 1 < statement.Count && statement[index + 1].Text == "(")
                {
                    index = FindClosingParenthesis(statement, index + 1);
                    continue;
                }

                result.Add(token);
            }

            return result;
        }

        private static int SkipAngles(List<Token> statement, int open)
        {
            var depth = 0;
            for (var index = open; index < statement.Count; index++)
            {
                if (statement[index].Text == "<") depth++;
                else if (statement[index].Text == ">" && --depth == 0) return index;
            }

            return statement.Count - 1;
        }

        private static int FindClosingParenthesis(List<Token> statement, int open)
        {
            var depth = 0;
            for (var index = open; index < statement.Count; index++)
            {
                if (statement[index].Text == "(") depth++;
                else if (statement[index].Text == ")" && --depth == 0) return index;
            }

            return statement.Count - 1;
        }

        private static int IndexAtDepthZero(List<Token> statement, string text)
        {
            var depth = 0;
            for (var index = 0; index < statement.Count; index++)
            {
                var current = statement[index].Text;
                if (depth == 0 && current == text) return index;
                if (current is "(" or "[") depth++;
                else if (current is ")" or "]") depth--;
            }

            return -1;
        }

        private static List<List<Token>> SplitAtDepthZero(List<Token> statement, int start, string separator)
        {
            var result = new List<List<Token>> { new() };
            var depth = 0;
            var angles = 0;
            for (var index = start; index < statement.Count; index++)
            {
                var current = statement[index].Text;
                if (current is "(" or "[") depth++;
                else if (current is ")" or "]") depth--;
                else if (current == "<") angles++;
                else if (current == ">" && angles > 0) angles--;
                else if (current == separator && depth == 0 && angles == 0)
                {
                    result.Add([]);
                    continue;
                }

                result[^1].Add(statement[index]);
            }

            return result;
        }

        private void SkipBalancedBraces()
        {
            var depth = 0;
            for (; _position < tokens.Count; _position++)
            {
                if (tokens[_position].Text == "{") depth++;
                else if (tokens[_position].Text == "}" && --depth == 0)
                {
                    _position++;
                    return;
                }
            }
        }
    }
}
