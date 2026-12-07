namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal static class MySqlExpressionCanonicalizer
{
    /// <summary>Retains literal roles before MySQL converts quotes into catalog-only escaped delimiters.</summary>
    internal static IReadOnlyList<MySqlExpressionCatalogCandidate> BuildComparisonCandidates(
        string expression,
        bool includeMySqlEncodedDisplay
    )
    {
        var displays = BuildCatalogDisplayCandidates(expression, includeMySqlEncodedDisplay: false);
        var candidates = new List<MySqlExpressionCatalogCandidate>(displays.Count * 2);

        // WHY: Index the retained display list without changing candidate order or ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var displayIndex = 0; displayIndex < displays.Count; displayIndex++)
        {
            var display = displays[displayIndex];

            candidates.Add(CreateComparisonCandidate(display));
            candidates.Add(
                CreateComparisonCandidate(
                    display,
                    mySqlEncoded: includeMySqlEncodedDisplay,
                    mariaDbEscaped: !includeMySqlEncodedDisplay));
        }

        return candidates;
    }

    /// <summary>Converts one expected SQL display without reparsing the resulting encoded catalog text.</summary>
    internal static MySqlExpressionCatalogCandidate CreateComparisonCandidate(
        string expression,
        bool mySqlEncoded = false,
        bool mariaDbEscaped = false
    )
    {
        var builder = new StringBuilder(expression.Length);
        List<MySqlExpressionCatalogLiteral>? literals = null;
        var bytes = 0;

        // WHY: Advance exact UTF-16 offsets across quoted tokens so escapes cannot expose a false SQL boundary.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < expression.Length;)
        {
            var start = index;
            var quote = expression[index];
            if (quote is not ('\'' or '"' or '`'))
            {
                do
                {
                    index++;
                } while (index < expression.Length
                    && expression[index] is not ('\'' or '"' or '`'));

                var part = expression.AsSpan(start, index - start);
                builder.Append(part);
                bytes += Encoding.UTF8.GetByteCount(part);
                continue;
            }

            index = FindQuotedEnd(expression, index, quote);
            var token = expression[start..index];
            var rendered = mySqlEncoded switch
            {
                true when quote == '`' => RenderMySqlCatalogIdentifier(token),
                true => RenderMySqlCatalogString(token, quote),
                _ when mariaDbEscaped && quote != '`' => RenderMariaDbCatalogString(token, quote),
                _ => token,
            };

            var length = Encoding.UTF8.GetByteCount(rendered);
            if (quote != '`')
            {
                (literals ??= []).Add(new MySqlExpressionCatalogLiteral(bytes + 1, length, rendered));
            }

            builder.Append(rendered);
            bytes += length;
        }

        return new MySqlExpressionCatalogCandidate(
            builder.ToString(),
            literals is null
                ? Array.Empty<MySqlExpressionCatalogLiteral>()

                // WHY: Retain fluent materialization and its existing snapshot
                // ownership rather than replacing this boundary with a spread.
                // ReSharper disable once UseCollectionExpression
                : literals.ToArray());
    }

    /// <summary>Serializes a proven quoted value in MariaDB's native apostrophe-escape display form.</summary>
    private static string RenderMariaDbCatalogString(
        string token,
        char quote
    ) => "'"
        + token[1..^1]
            .Replace(new string(quote, 2), quote.ToString(), StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal)
        + "'";

    public static IReadOnlyList<string> BuildCatalogDisplayCandidates(
        string quotedExpression,
        bool includeMySqlEncodedDisplay
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(quotedExpression);

        var normalizedExpression = RemoveBalancedOuterParentheses(quotedExpression.Trim());
        var candidates = BuildCandidates(TokenizeCatalogDisplay(normalizedExpression, encodeForMySqlCatalog: false));
        if (includeMySqlEncodedDisplay)
        {
            candidates.AddRange(
                BuildCandidates(TokenizeCatalogDisplay(normalizedExpression, encodeForMySqlCatalog: true)));
        }

        return candidates
            .Distinct(StringComparer.Ordinal)

            // WHY: Retain fluent materialization and its existing snapshot
            // ownership rather than replacing this boundary with a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static List<string> BuildCandidates(
        IReadOnlyList<CatalogToken> tokens
    )
    {
        var flat = string
            .Concat(tokens.Select(static token => token.Text))
            .Trim();

        // MySQL and MariaDB may add outer or per-term parentheses when they
        // expose expressions through INFORMATION_SCHEMA.
        var candidates = new List<string>
        {
            flat,
            $"({flat})",
        };

        if (tokens.Any(static token => token.IsTopLevelBooleanOperator))
        {
            var hasTopLevelAnd = tokens.Any(static token => token is { IsTopLevelBooleanOperator: true, Text: "and" });
            var termHasOr = false;
            var unwrapped = new StringBuilder();
            var builder = new StringBuilder("((");
            var term = new StringBuilder();

            // WHY: Index this stable list while preserving its order and ownership.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
            {
                var token = tokens[tokenIndex];

                if (!token.IsTopLevelBooleanOperator)
                {
                    term.Append(token.Text);
                    termHasOr |= token.IsBooleanOr;
                    continue;
                }

                if (unwrapped.Length > 0)
                {
                    unwrapped.Append(' ');
                }

                // WHY: Both display forms use the same immutable term; render and trim it once.
                var trimmedTerm = term
                    .ToString()
                    .Trim();

                var booleanOperator = token.Text.Trim();

                // WHY: Removing an OR group's parentheses under AND changes the
                // CHECK's meaning. Retain those groups instead of admitting a
                // differently associated native clause as an equivalent alias.
                unwrapped
                    .Append(
                        hasTopLevelAnd && termHasOr
                            ? trimmedTerm
                            : RemoveBalancedOuterParentheses(trimmedTerm))
                    .Append(' ')
                    .Append(booleanOperator);

                builder
                    .Append(trimmedTerm)
                    .Append(") ")
                    .Append(booleanOperator)
                    .Append(" (");

                term.Clear();
                termHasOr = false;
            }

            var finalTerm = term
                .ToString()
                .Trim();

            unwrapped
                .Append(' ')
                .Append(
                    hasTopLevelAnd && termHasOr
                        ? finalTerm
                        : RemoveBalancedOuterParentheses(finalTerm));

            builder
                .Append(finalTerm)
                .Append("))");

            candidates.Add(unwrapped.ToString());
            candidates.Add(builder.ToString());
        }

        return candidates;
    }

    private static List<CatalogToken> TokenizeCatalogDisplay(
        string expression,
        bool encodeForMySqlCatalog
    )
    {
        List<CatalogToken> tokens = [];
        var depth = 0;
        var caseDepth = 0;

        // Boolean terms are regrouped only at depth zero; nested predicates
        // must retain their original parenthesis structure.
        // WHY: Advance exact UTF-16 offsets across quoted tokens so escapes cannot expose a false SQL boundary.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < expression.Length;)
        {
            var current = expression[index];
            if (char.IsWhiteSpace(current))
            {
                while (index < expression.Length
                    && char.IsWhiteSpace(expression[index]))
                {
                    index++;
                }

                tokens.Add(new CatalogToken(" "));
                continue;
            }

            // WHY: Identifier and string quotes select different native serializers before exiting the scan iteration.
            // ReSharper disable once ConvertIfStatementToSwitchStatement
            if (current == '`')
            {
                var end = FindQuotedEnd(expression, index, current);
                var token = expression[index..end];
                tokens.Add(
                    new CatalogToken(
                        encodeForMySqlCatalog
                            ? RenderMySqlCatalogIdentifier(token)
                            : token));

                index = end;
                continue;
            }

            if (current is '\'' or '"')
            {
                var end = FindQuotedEnd(expression, index, current);
                var token = expression[index..end];
                tokens.Add(
                    new CatalogToken(
                        encodeForMySqlCatalog
                            ? RenderMySqlCatalogString(token, current)
                            : token));

                index = end;
                continue;
            }

            if (current == '(')
            {
                depth++;
                tokens.Add(new CatalogToken("("));
                index++;
                continue;
            }

            if (current == ')')
            {
                depth--;
                tokens.Add(new CatalogToken(")"));
                index++;
                continue;
            }

            if (current == '_'
                || char.IsLetter(current))
            {
                var start = index++;
                while (index < expression.Length
                    && (expression[index] == '_'
                        || expression[index] == '$'
                        || char.IsLetterOrDigit(expression[index])))
                {
                    index++;
                }

                var word = expression[start..index]
                    .ToLowerInvariant();

                switch (word)
                {
                    case "case":
                        caseDepth++;
                        break;
                    case "end" when caseDepth > 0:
                        caseDepth--;
                        break;
                }

                // WHY: AND/OR inside searched CASE conditions do not split
                // the enclosing expression, even without parentheses in the
                // native MariaDB display. Quoted CASE/END tokens never enter
                // this branch and therefore cannot change parser depth.
                tokens.Add(
                    new CatalogToken(
                        word,
                        depth == 0 && caseDepth == 0 && word is "and" or "or",
                        IsBooleanOr: caseDepth == 0 && word == "or"));

                continue;
            }

            tokens.Add(new CatalogToken(current.ToString()));
            index++;
        }

        return tokens;
    }

    /// <summary>Shares quote boundaries with native comparisons without reinterpreting token contents.</summary>
    private static int FindQuotedEnd(
        string expression,
        int index,
        char quote
    )
    {
        index++;
        while (index < expression.Length)
        {
            var current = expression[index++];
            if (current == '\\'
                && quote != '`'
                && index < expression.Length)
            {
                index++;
                continue;
            }

            if (current != quote)
            {
                continue;
            }

            if (index < expression.Length
                && expression[index] == quote)
            {
                index++;
                continue;
            }

            return index;
        }

        throw new ArgumentException("The SQL expression contains an unterminated quoted token.", nameof(expression));
    }

    private static string RenderMySqlCatalogIdentifier(
        string token
    )
    {
        // MySQL 8 can expose UTF-8 expression tokens through a single-byte
        // INFORMATION_SCHEMA display. This encoded form is only an additional
        // MySQL catalog candidate; the canonical token remains authoritative,
        // and MariaDB does not opt into this candidate path.
        var escaped = token[1..^1]
            .Replace("\\", @"\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);

        return $"`{Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(escaped))}`";
    }

    private static string RenderMySqlCatalogString(
        string token,
        char quote
    )
    {
        // Keep literals on the same catalog-display path as quoted identifiers
        // so one server-rendered expression is compared under one encoding rule.
        var inner = token[1..^1]
            .Replace(new string(quote, 2), quote.ToString(), StringComparison.Ordinal)
            .Replace("\\", @"\\", StringComparison.Ordinal)

            // WHY: MySQL's catalog display escapes the literal's own quote
            // before escaping its surrounding serialized string. A value
            // apostrophe therefore has three backslashes, not the delimiter's one.
            .Replace("'", @"\\\'", StringComparison.Ordinal);

        var rendered = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(inner));

        return $@"_utf8mb4\'{rendered}\'";
    }

    private static string RemoveBalancedOuterParentheses(
        string expression
    )
    {
        while (expression is ['(', _, ..]
            && expression[^1] == ')'
            && OuterParenthesesEncloseExpression(expression))
        {
            expression = expression[1..^1]
                .Trim();
        }

        return expression;
    }

    private static bool OuterParenthesesEncloseExpression(
        string expression
    )
    {
        var depth = 0;
        var quote = '\0';

        // WHY: Track quote escapes and parenthesis depth at exact UTF-16 offsets before slicing SQL.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < expression.Length; index++)
        {
            var current = expression[index];
            if (quote != '\0')
            {
                if (current == '\\'
                    && quote != '`'
                    && index + 1 < expression.Length)
                {
                    index++;
                    continue;
                }

                if (current == quote)
                {
                    if (index + 1 < expression.Length
                        && expression[index + 1] == quote)
                    {
                        index++;
                    }
                    else
                    {
                        quote = '\0';
                    }
                }

                continue;
            }

            if (current is '\'' or '"' or '`')
            {
                quote = current;
                continue;
            }

            switch (current)
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    if (depth == 0
                        && index != expression.Length - 1)
                    {
                        return false;
                    }

                    break;
            }

            if (depth < 0)
            {
                return false;
            }
        }

        return depth == 0 && quote == '\0';
    }

    private readonly record struct CatalogToken(
        string Text,
        bool IsTopLevelBooleanOperator = false,
        bool IsBooleanOr = false
    );
}
