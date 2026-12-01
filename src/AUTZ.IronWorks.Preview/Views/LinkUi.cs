using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>Shared hyperlink rendering for Pings cards and Jabber room topics.</summary>
internal static class LinkUi
{
    private static readonly Regex Urls = new(@"https?://[^\s<>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Hyperlink Link(string text, Uri uri)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = uri, Foreground = Brushes.DeepSkyBlue };
        link.RequestNavigate += (_, e) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Services.Log.Debug("LINK", "couldn't open " + e.Uri.AbsoluteUri + ": " + ex.GetType().Name);
            }
            e.Handled = true;
        };
        return link;
    }

    private static bool TryHttp(string value, out Uri uri)
    {
        uri = null!;
        return Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
               (parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) &&
               (uri = parsed) is not null;
    }

    public static void AddLinkedText(TextBlock target, string text) => AddLinkedText(target.Inlines, text);

    /// <summary>Adds text to any inline collection (a TextBlock topic or a chat paragraph), making http(s) links clickable.</summary>
    public static void AddLinkedText(InlineCollection target, string text)
    {
        int cursor = 0;
        foreach (Match match in Urls.Matches(text))
        {
            if (match.Index > cursor) target.Add(new Run(text[cursor..match.Index]));
            string raw = match.Value;
            string url = raw.TrimEnd('.', ',', ')');
            if (TryHttp(url, out var uri))
            {
                target.Add(Link(url, uri));
                // Keep the punctuation that ended the sentence, instead of swallowing it into the link.
                if (url.Length < raw.Length) target.Add(new Run(raw[url.Length..]));
            }
            else target.Add(new Run(raw));
            cursor = match.Index + match.Length;
        }
        if (cursor < text.Length) target.Add(new Run(text[cursor..]));
    }

    /// <summary>
    /// Renders a short label before a trailing URL as the link text and hides the URL.
    /// Falls back to showing the URL itself for standalone or long-form prose links.
    /// </summary>
    public static void AddLabeledUrl(TextBlock target, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var match = Urls.Match(text);
        if (!match.Success)
        {
            target.Inlines.Add(new Run(text));
            return;
        }
        string url = match.Value.TrimEnd('.', ',', ')');
        if (!TryHttp(url, out var uri))
        {
            AddLinkedText(target, text);
            return;
        }

        string trimmed = text.TrimEnd();
        bool urlIsLast = trimmed.EndsWith(url, StringComparison.OrdinalIgnoreCase);
        string label = text[..match.Index].Trim().TrimEnd('-', '–', '—', ':', '|').Trim();
        if (!urlIsLast || label.Length == 0 || label.Length > 40)
        {
            AddLinkedText(target, text);
            return;
        }

        if (Regex.IsMatch(label, @"\bComms$", RegexOptions.IgnoreCase) && label.Length > 5)
        {
            string linkText = label[..^5].TrimEnd();
            if (linkText.Length > 0)
            {
                target.Inlines.Add(Link(linkText, uri));
                target.Inlines.Add(new Run(label[linkText.Length..]));
                return;
            }
        }
        target.Inlines.Add(Link(label, uri));
    }

    /// <summary>Renders "Name (fitting ...)" with the mapped doctrine name clickable.</summary>
    public static void AddDoctrine(TextBlock target, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        int open = value.IndexOf('(');
        string name = (open >= 0 ? value[..open] : value).Trim();
        string tail = open >= 0 ? value[open..] : "";
        if (name.Length == 0)
        {
            target.Inlines.Add(new Run(value));
            return;
        }
        if (DoctrineLinks.ByName.TryGetValue(name, out string? url) && TryHttp(url, out var uri))
            target.Inlines.Add(Link(name, uri));
        else
            AddLinkedText(target, name); // an unmapped doctrine may still be a bare URL
        if (tail.Length > 0) target.Inlines.Add(new Run(tail));
    }
}
