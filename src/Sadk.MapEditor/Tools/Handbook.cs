using System.Net;
using System.Text;
using Sadk.Engine;
using Godot;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Sadk.Engine.Assets;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The editor's handbook (docs/remake/map-editor.md §3, Help): Markdown pages found in the virtual file system
/// (<c>mapeditor/handbook/handbook.&lt;language&gt;.md</c>, so a mod lays its own over the base game's, and
/// <c>mapeditor/handbook/&lt;name&gt;.&lt;language&gt;.md</c> adds a page after it) turned into one self-contained HTML file: the pictures
/// the pages name embedded as data URIs, a table of contents made from the headings, a stylesheet in the game's colours. The file
/// lies in the user's cache folder and is opened with the system's default program (<c>OS.ShellOpen</c>), so it is read beside the
/// editor in a window of its own. A picture that is missing (the pictures are taken from the player's own installation by
/// <c>tools/handbook-shots.sh</c> and are not part of the repository) shows its caption instead.
/// </summary>
public static class Handbook
{
    /// <summary>
    /// The folder of the pages in the virtual file system.
    /// </summary>
    public const string Folder = "mapeditor/handbook/";

    /// <summary>
    /// The text of the table of contents' place in a page: a paragraph of its own.
    /// </summary>
    public const string ContentsMarker = "[TOC]";

    /// <summary>
    /// The page languages to try for the player's language, best first: the locale itself (<c>pt-br</c>), its language (<c>pt</c>),
    /// then English, which the base game always has. A mod's page in any other language is found by the first two.
    /// </summary>
    public static List<string> PageLanguages(string playerLanguage)
    {
        var chain = new List<string>();
        var locale = playerLanguage.Trim().Replace('_', '-').ToLowerInvariant();
        if (locale.Length > 0) chain.Add(locale);
        if (locale.IndexOf('-') is > 0 and var dash) chain.Add(locale[..dash]);
        if (!chain.Contains("en")) chain.Add("en");
        return chain;
    }

    /// <summary>
    /// The pages of a language in their order: <c>handbook.&lt;language&gt;.md</c> first (the file the topmost layer has), then the
    /// pages of other names by name; the Markdown texts. Empty when there is no page of that language.
    /// </summary>
    public static List<string> Pages(VirtualFileSystem vfs, string language)
    {
        string suffix = $".{language}.md";
        var names = vfs.EnumerateFiles()
            .Where(e => e.Path.StartsWith(Folder, StringComparison.Ordinal) && e.Path.EndsWith(suffix, StringComparison.Ordinal)
                && e.Path.IndexOf('/', Folder.Length) < 0)
            .Select(e => e.Path).Distinct()
            .OrderBy(p => p == Folder + "handbook" + suffix ? 0 : 1).ThenBy(p => p, StringComparer.Ordinal);
        var pages = new List<string>();
        foreach (var path in names)
            if (vfs.Find(path) is { } entry)
                pages.Add(System.Text.Encoding.UTF8.GetString(vfs.ReadAllBytes(entry)));
        return pages;
    }

    /// <summary>
    /// The pictures' bytes: the file named relative to the pages' folder, or null. The German pages' pictures lie in
    /// <c>pictures/de/</c>; one that is not there falls back to the English one in <c>pictures/</c>.
    /// </summary>
    public static Func<string, byte[]?> PicturesOf(VirtualFileSystem vfs) => name =>
    {
        byte[]? Read(string n) => vfs.Find(LogicalPath.Combine(Folder.TrimEnd('/'), n)) is { } entry ? vfs.ReadAllBytes(entry) : null;
        if (Read(name) is { } bytes) return bytes;
        var parts = name.Split('/');
        return parts.Length == 3 && parts[0] == "pictures" && parts[1].Length == 2 ? Read($"pictures/{parts[2]}") : null;
    };

    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

    /// <summary>
    /// The pages as one HTML document.
    /// </summary>
    /// <param name="language">the page language (<c>en</c>, <c>de</c>), the document's <c>lang</c></param>
    /// <param name="pages">the Markdown texts, one chapter each</param>
    /// <param name="picture">the bytes of a picture by the path the Markdown names, null when there is none</param>
    public static string Html(string language, IReadOnlyList<string> pages, Func<string, byte[]?> picture)
    {
        var body = new StringBuilder();
        string title = "";
        foreach (var page in pages)
        {
            var document = Markdown.Parse(page.Replace("\r\n", "\n"), Pipeline);
            if (title.Length == 0 && document.OfType<HeadingBlock>().FirstOrDefault(h => h.Level == 1) is { Inline: { } t })
                title = Plain(t);
            Pictures(document, picture);
            body.Append(RenderPage(document));
        }
        if (title.Length == 0) title = "Handbook";
        return $"<!DOCTYPE html>\n<html lang=\"{language}\">\n<head>\n<meta charset=\"utf-8\">\n<title>{WebUtility.HtmlEncode(title)}</title>\n" +
               $"<style>\n{Style}</style>\n</head>\n<body>\n<main>\n{body}</main>\n</body>\n</html>\n";
    }

    // one page: its HTML, the table of contents' marker filled with the page's headings
    static string RenderPage(MarkdownDocument document)
    {
        string html = Markdown.ToHtml(document, Pipeline);
        var toc = new StringBuilder("<ul>");
        bool item = false, nested = false;
        foreach (var h in document.OfType<HeadingBlock>().Where(h => h.Level is 2 or 3))
        {
            if (h.GetAttributes().Id is not { Length: > 0 } id) continue;
            string link = $"<a href=\"#{id}\">{WebUtility.HtmlEncode(Plain(h.Inline))}</a>";
            if (h.Level == 2)
            {
                if (nested) toc.Append("</ul>");
                if (item) toc.Append("</li>");
                toc.Append($"<li>{link}");
                item = true;
                nested = false;
            }
            else
            {
                if (!nested) { toc.Append("<ul>"); nested = true; }
                toc.Append($"<li>{link}</li>");
            }
        }
        if (nested) toc.Append("</ul>");
        if (item) toc.Append("</li>");
        toc.Append("</ul>");
        return html.Replace($"<p>{ContentsMarker}</p>", $"<nav class=\"contents\">{toc}</nav>", StringComparison.Ordinal);
    }

    // the text of an inline run without its markup
    static string Plain(ContainerInline? inline)
    {
        var sb = new StringBuilder();
        if (inline is not null)
            foreach (var i in inline.Descendants())
                switch (i)
                {
                    case LiteralInline l: sb.Append(l.Content.ToString()); break;
                    case CodeInline c: sb.Append(c.Content); break;
                }
        return sb.ToString();
    }

    // a picture alone in its paragraph becomes a figure with its caption; one that has no file shows the caption in a frame
    static void Pictures(MarkdownDocument document, Func<string, byte[]?> picture)
    {
        foreach (var paragraph in document.Descendants<ParagraphBlock>().ToList())
        {
            if (paragraph.Inline is not { FirstChild: LinkInline { IsImage: true } link } inline || link.NextSibling is not null) continue;
            string caption = WebUtility.HtmlEncode(Plain(link));
            string html;
            if (link.Url is { Length: > 0 } url && Data(url, picture) is { } uri)
                html = $"<figure><img src=\"{uri}\" alt=\"{caption}\"><figcaption>{caption}</figcaption></figure>";
            else
                html = $"<figure class=\"missing\"><figcaption>{caption}</figcaption></figure>";
            link.Remove();
            inline.AppendChild(new HtmlInline(html));
        }
    }

    static string? Data(string url, Func<string, byte[]?> picture)
    {
        if (picture(url) is not { Length: > 0 } bytes) return null;
        string mime = url.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
            : url.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg"
            : "application/octet-stream";
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    /// <summary>
    /// The picture names the pages show: every image of the Markdown by the path it is written with, in order.
    /// </summary>
    public static List<string> PictureNames(string markdown) =>
        Markdown.Parse(markdown, Pipeline).Descendants().OfType<LinkInline>().Where(l => l.IsImage && l.Url is { Length: > 0 })
            .Select(l => l.Url!).ToList();

    /// <summary>
    /// The handbook in the player's language turned into HTML and written into the user's cache folder; the file's path, or null when
    /// there is no page.
    /// </summary>
    internal static string? Write(VirtualFileSystem vfs, string playerLanguage)
    {
        string language = "en";
        var pages = new List<string>();
        foreach (var candidate in PageLanguages(playerLanguage))
            if (Pages(vfs, candidate) is { Count: > 0 } found)
            {
                (language, pages) = (candidate, found);
                break;
            }
        if (pages.Count == 0) return null;
        string folder = System.IO.Path.Combine(UserData.Root, "cache", "mapeditor");
        System.IO.Directory.CreateDirectory(folder);
        string path = System.IO.Path.Combine(folder, $"handbook.{language}.html");
        System.IO.File.WriteAllText(path, Html(language, pages, PicturesOf(vfs)), new UTF8Encoding(false));
        return path;
    }

    /// <summary>
    /// Opens the handbook with the system's default program; the file's path, or null when there is no page or no program.
    /// </summary>
    internal static string? Open(VirtualFileSystem vfs)
    {
        var path = Write(vfs, Locale.Language);
        if (path is null) return null;
        return OS.ShellOpen(path) == Error.Ok ? path : null;
    }

    const string Style = """
        :root { color-scheme: dark; }
        body { margin: 0; background: #2b1d12; color: #e9dcc4; font: 17px/1.55 Georgia, "Palatino Linotype", serif; }
        main { max-width: 960px; margin: 0 auto; padding: 24px 28px 80px; }
        h1, h2, h3, h4 { color: #e6b955; font-weight: normal; line-height: 1.25; }
        h1 { font-size: 2.2em; border-bottom: 2px solid #7a5527; padding-bottom: .2em; }
        h2 { font-size: 1.6em; margin-top: 2.2em; border-bottom: 1px solid #5b4020; padding-bottom: .15em; }
        h3 { font-size: 1.25em; margin-top: 1.6em; }
        a { color: #f0cf85; }
        a:hover { color: #fff1c8; }
        nav.contents { background: #35241540; border: 1px solid #5b4020; border-radius: 6px; padding: 6px 22px; margin: 1em 0 2em; }
        nav.contents ul { margin: .2em 0; padding-left: 1.2em; }
        nav.contents li { margin: .1em 0; }
        code, kbd { background: #1d130b; border: 1px solid #4b3319; border-radius: 4px; padding: 0 .35em; font: .92em/1.4 Consolas, "DejaVu Sans Mono", monospace; color: #f4e6c4; }
        table { border-collapse: collapse; margin: 1em 0; width: 100%; }
        th, td { border: 1px solid #5b4020; padding: 5px 10px; text-align: left; vertical-align: top; }
        th { background: #3d2915; color: #e6b955; font-weight: normal; }
        tr:nth-child(even) td { background: #32221400; background: #301f12; }
        figure { margin: 1.4em 0; text-align: center; }
        figure img { max-width: 100%; height: auto; border: 2px solid #7a5527; border-radius: 4px; box-shadow: 0 4px 14px #000a; }
        figcaption { color: #bfa77e; font-size: .88em; font-style: italic; margin-top: .4em; }
        figure.missing { border: 1px dashed #5b4020; padding: 2.5em 1em; }
        blockquote { margin: 1em 0; padding: .1em 1em; border-left: 4px solid #7a5527; background: #33231499; }
        hr { border: 0; border-top: 1px solid #5b4020; margin: 2em 0; }
        """;
}
