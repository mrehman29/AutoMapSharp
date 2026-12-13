using System;
using System.Collections.Generic;
using System.IO;

namespace AutoMapSharp.Tests.DocSnippets;

public sealed record DocSnippet(
    string RelativePath,
    string FileName,
    int LineNumber,
    string Code,
    string? ChainReceiver = null,
    string? IgnoreReason = null)
{
    public override string ToString() => $"{RelativePath}:{LineNumber}";
}

public static class MarkdownSnippetExtractor
{
    public static string FindRepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AutoMapSharp.sln"))
                && Directory.Exists(Path.Combine(dir, "docs", "features")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate repository root containing AutoMapSharp.sln and docs/features starting from '{AppContext.BaseDirectory}'.");
    }

    public static IReadOnlyList<DocSnippet> ExtractFeatureSnippets()
    {
        string repoRoot = FindRepositoryRoot();
        string featuresDir = Path.Combine(repoRoot, "docs", "features");
        string[] files = Directory.GetFiles(featuresDir, "*.md", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);

        var snippets = new List<DocSnippet>();
        foreach (string filePath in files)
        {
            string relativePath = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
            string fileName = Path.GetFileName(filePath);
            string markdown = File.ReadAllText(filePath);
            snippets.AddRange(ExtractFromMarkdown(markdown, relativePath, fileName));
        }

        return snippets;
    }

    public static IReadOnlyList<DocSnippet> ExtractFromMarkdown(
        string markdown,
        string relativePath,
        string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        fileName ??= Path.GetFileName(relativePath);
        string[] lines = NormalizeLines(markdown);

        var snippets = new List<DocSnippet>();
        string? pendingChain = null;
        string? pendingIgnore = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];

            if (TryParseFenceOpen(line, out char fenceChar, out int fenceLen, out string infoString))
            {
                int openLineNumber = i + 1;
                string? chainForFence = pendingChain;
                string? ignoreForFence = pendingIgnore;
                pendingChain = null;
                pendingIgnore = null;

                var bodyLines = new List<string>();
                bool closed = false;
                for (i++; i < lines.Length; i++)
                {
                    if (IsFenceClose(lines[i], fenceChar, fenceLen))
                    {
                        closed = true;
                        break;
                    }

                    bodyLines.Add(lines[i]);
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        $"Unclosed code fence starting at {relativePath}:{openLineNumber}.");
                }

                if (IsCSharpLanguage(infoString))
                {
                    string code = string.Join("\n", bodyLines);
                    snippets.Add(new DocSnippet(
                        relativePath,
                        fileName,
                        openLineNumber,
                        code,
                        chainForFence,
                        ignoreForFence));
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (TryParseSnippetDirective(line, relativePath, i + 1, out string? chain, out string? ignore))
            {
                pendingChain = chain;
                pendingIgnore = ignore;
                continue;
            }

            // Any non-whitespace, non-directive prose clears any pending directive.
            pendingChain = null;
            pendingIgnore = null;
        }

        return snippets;
    }

    private static string[] NormalizeLines(string markdown)
    {
        string normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
                                    .Replace('\r', '\n');
        return normalized.Split('\n');
    }

    private static bool TryParseFenceOpen(
        string line,
        out char fenceChar,
        out int fenceLength,
        out string infoString)
    {
        fenceChar = default;
        fenceLength = 0;
        infoString = string.Empty;

        int idx = CountLeadingSpaces(line, maxSpaces: 3);
        if (idx < 0 || idx >= line.Length)
        {
            return false;
        }

        char ch = line[idx];
        if (ch is not ('`' or '~'))
        {
            return false;
        }

        int endFence = idx;
        while (endFence < line.Length && line[endFence] == ch)
        {
            endFence++;
        }

        int len = endFence - idx;
        if (len < 3)
        {
            return false;
        }

        string info = line[endFence..].Trim();
        if (ch == '`' && info.Contains('`', StringComparison.Ordinal))
        {
            return false;
        }

        fenceChar = ch;
        fenceLength = len;
        infoString = info;
        return true;
    }

    private static bool IsFenceClose(string line, char fenceChar, int minFenceLength)
    {
        int idx = CountLeadingSpaces(line, maxSpaces: 3);
        if (idx < 0 || idx >= line.Length)
        {
            return false;
        }

        int endFence = idx;
        while (endFence < line.Length && line[endFence] == fenceChar)
        {
            endFence++;
        }

        if (endFence - idx < minFenceLength)
        {
            return false;
        }

        for (int j = endFence; j < line.Length; j++)
        {
            if (!char.IsWhiteSpace(line[j]))
            {
                return false;
            }
        }

        return true;
    }

    private static int CountLeadingSpaces(string line, int maxSpaces)
    {
        int spaces = 0;
        while (spaces < line.Length && line[spaces] == ' ')
        {
            spaces++;
            if (spaces > maxSpaces)
            {
                return -1;
            }
        }

        return spaces;
    }

    private static bool IsCSharpLanguage(string infoString)
    {
        if (string.IsNullOrWhiteSpace(infoString))
        {
            return false;
        }

        string firstToken = infoString.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        return firstToken.Equals("csharp", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("cs", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("c#", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseSnippetDirective(
        string line,
        string relativePath,
        int lineNumber,
        out string? chainReceiver,
        out string? ignoreReason)
    {
        chainReceiver = null;
        ignoreReason = null;

        string trimmed = line.Trim();
        if (!trimmed.StartsWith("<!--", StringComparison.Ordinal) || !trimmed.EndsWith("-->", StringComparison.Ordinal))
        {
            return false;
        }

        string inner = trimmed[4..^3].Trim();
        if (!inner.StartsWith("snippet:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string body = inner["snippet:".Length..].Trim();
        if (body.StartsWith("chain ", StringComparison.OrdinalIgnoreCase)
            || body.Equals("chain", StringComparison.OrdinalIgnoreCase))
        {
            string receiver = body.Length > 5 ? body[5..].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(receiver))
            {
                throw new InvalidOperationException(
                    $"Invalid snippet:chain directive without receiver expression at {relativePath}:{lineNumber}.");
            }

            chainReceiver = receiver;
            return true;
        }

        if (body.StartsWith("ignore:", StringComparison.OrdinalIgnoreCase)
            || body.Equals("ignore", StringComparison.OrdinalIgnoreCase))
        {
            string reason = body.Length > 6 && body[6] == ':' ? body[7..].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InvalidOperationException(
                    $"Invalid snippet:ignore directive without a non-empty reason at {relativePath}:{lineNumber}.");
            }

            ignoreReason = reason;
            return true;
        }

        throw new InvalidOperationException(
            $"Unrecognized snippet directive '<!-- snippet:{body} -->' at {relativePath}:{lineNumber}.");
    }
}
