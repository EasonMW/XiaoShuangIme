using System.Text;

namespace ShuangpinIme.Core.Text;

/// <summary>
/// Cross-platform full-width conversion and stateful Chinese punctuation mapping.
/// </summary>
public sealed class TextTransform
{
    private bool _doubleQuoteOpen;
    private bool _singleQuoteOpen;

    public static string ToFullWidth(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            if (c == ' ') sb.Append('\u3000');
            else if (c >= 0x21 && c <= 0x7E) sb.Append((char)(c + 0xFEE0));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public string? MapChinesePunctuation(char asciiChar)
    {
        switch (asciiChar)
        {
            case ',': return "，";
            case '.': return "。";
            case '?': return "？";
            case '!': return "！";
            case ':': return "：";
            case ';': return "；";
            case '(': return "（";
            case ')': return "）";
            case '<': return "《";
            case '>': return "》";
            case '\\': return "、";
            case '[': return "【";
            case ']': return "】";
            case '^': return "……";
            case '_': return "——";
            case '~': return "～";
            case '$': return "￥";
            case '"':
                _doubleQuoteOpen = !_doubleQuoteOpen;
                return _doubleQuoteOpen ? "“" : "”";
            case '\'':
                _singleQuoteOpen = !_singleQuoteOpen;
                return _singleQuoteOpen ? "‘" : "’";
            default:
                return null;
        }
    }

    public void ResetQuotes()
    {
        _doubleQuoteOpen = false;
        _singleQuoteOpen = false;
    }
}
