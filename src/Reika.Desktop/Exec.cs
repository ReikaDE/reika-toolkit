// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;

namespace Reika.Desktop;

/// <summary>
/// The <c>Exec</c> key: quoting and field codes, as the Desktop Entry
/// Specification 1.5 has them.
/// </summary>
public static class Exec
{
    /// <summary>
    /// The program and its arguments for an <c>Exec</c> value. Files and
    /// URLs fill <c>%f %F %u %U</c>; <c>%i %c %k</c> are the icon, the name,
    /// and the file; <c>%d %D %n %N %v %m</c> are dropped; <c>%%</c> is
    /// <c>%</c>. <c>null</c> when the value is malformed (an open quote).
    /// </summary>
    public static IReadOnlyList<string>? Arguments(string exec, IReadOnlyList<string>? files = null,
        string icon = "", string name = "", string path = "")
    {
        var words = Split(exec);
        if (words is null || words.Count == 0)
            return null;
        files ??= [];
        var args = new List<string>();
        foreach (var word in words)
        {
            // A field code alone in its word can become several or none.
            switch (word)
            {
                case "%f" or "%u":
                    if (files.Count > 0)
                        args.Add(files[0]);
                    continue;
                case "%F" or "%U":
                    args.AddRange(files);
                    continue;
                // Deprecated: dropped with their word.
                case "%d" or "%D" or "%n" or "%N" or "%v" or "%m":
                    continue;
                case "%i":
                    if (icon.Length > 0)
                    {
                        args.Add("--icon");
                        args.Add(icon);
                    }
                    continue;
            }
            var s = new StringBuilder();
            for (var i = 0; i < word.Length; i++)
            {
                if (word[i] != '%' || i + 1 == word.Length)
                {
                    s.Append(word[i]);
                    continue;
                }
                i++;
                switch (word[i])
                {
                    case '%': s.Append('%'); break;
                    case 'c': s.Append(name); break;
                    case 'k': s.Append(path); break;
                    case 'f' or 'u':
                        if (files.Count > 0)
                            s.Append(files[0]);
                        break;
                    // Deprecated or not in a word: nothing.
                    default: break;
                }
            }
            args.Add(s.ToString());
        }
        return args.Count == 0 ? null : args;
    }

    /// <summary>Words of an <c>Exec</c> value: spaces split, double quotes group, backslash escapes inside quotes.</summary>
    internal static List<string>? Split(string exec)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var inWord = false;
        for (var i = 0; i < exec.Length; i++)
        {
            var c = exec[i];
            if (c == '"')
            {
                inWord = true;
                for (i++; ; i++)
                {
                    if (i == exec.Length)
                        return null;
                    if (exec[i] == '"')
                        break;
                    if (exec[i] == '\\' && i + 1 < exec.Length && "\"`$\\".Contains(exec[i + 1]))
                        i++;
                    word.Append(exec[i]);
                }
            }
            else if (c is ' ' or '\t' or '\n')
            {
                if (inWord)
                    words.Add(word.ToString());
                word.Clear();
                inWord = false;
            }
            else
            {
                inWord = true;
                word.Append(c);
            }
        }
        if (inWord)
            words.Add(word.ToString());
        return words;
    }

    /// <summary>The program a value runs: its first word, without a folder.</summary>
    public static string? Program(string exec)
        => Split(exec) is [var first, ..] ? System.IO.Path.GetFileName(first) : null;
}
