using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Help;

namespace SeekAndDecode.App.ViewModels;

/// <summary>An entry of the Guide's side menu: a chapter, or a part of the open chapter (indented), or a search result.</summary>
/// <remarks>A class, not a record: the menu and its selection compare entries by reference.</remarks>
public sealed class GuideMenuItem(string title, GuideChapter? chapter, GuideSection? part)
{
    public string Title { get; } = title;

    public GuideChapter? Chapter { get; } = chapter;

    public GuideSection? Part { get; } = part;

    /// <summary>A part of a chapter: drawn indented under it.</summary>
    public bool IsPart => Chapter is not null && Part is not null;

    public override string ToString() => Title;
}

/// <summary>
/// Guide page (spec/20, decision M6-7): the chapters in a side menu; choosing one shows its overview and opens its parts under it, and a part shows
/// only that part. Searching lists the pages with matches instead.
/// </summary>
public sealed partial class GuidePageViewModel : PageViewModel
{
    public const string ShortcutsTitle = GuideContent.ShortcutsTitle;

    private readonly Dictionary<GuideChapter, GuideMenuItem> _chapterItems = [];
    private readonly Dictionary<GuideChapter, List<GuideMenuItem>> _partItems = [];
    private GuideChapter? _openChapter;
    private GuideMenuItem? _beforeSearch;
    private bool _syncing;

    public GuidePageViewModel()
    {
        foreach (var chapter in GuideContent.Chapters)
        {
            _chapterItems[chapter] = new GuideMenuItem(chapter.Title, chapter, null);
            _partItems[chapter] = [.. chapter.Parts.Select(p => new GuideMenuItem(p.Title, chapter, p))];
        }

        ShowChapters(_chapterItems[GuideContent.Chapters[0]]);
    }

    public override string Title => "Guide";

    /// <summary>The side menu: the chapters with the parts of the open one under it, or the pages with matches while searching.</summary>
    public ObservableCollection<GuideMenuItem> MenuItems { get; } = [];

    [ObservableProperty]
    public partial GuideMenuItem? SelectedItem { get; set; }

    /// <summary>The heading of the page shown: the chapter or the part.</summary>
    [ObservableProperty]
    public partial string ContentTitle { get; private set; } = "";

    /// <summary>The overview of a chapter; empty for a part.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverview))]
    public partial string Overview { get; private set; } = "";

    public bool HasOverview => Overview.Length > 0;

    /// <summary>The parts of the chapter shown, listed under its overview as links; empty for a part.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChapterParts))]
    public partial IReadOnlyList<GuideMenuItem> ChapterParts { get; private set; } = [];

    public bool HasChapterParts => ChapterParts.Count > 0;

    /// <summary>A part named under the overview of its chapter.</summary>
    [RelayCommand]
    private void OpenPart(GuideMenuItem? part)
    {
        if (part is not null)
        {
            SelectedItem = part;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<GuideTopic> Topics { get; private set; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>"5 topics found" while searching, "No topic matches ..." when nothing does.</summary>
    [ObservableProperty]
    public partial string SearchResultText { get; private set; } = "";

    public bool HasNoResults => MenuItems.Count == 0;

    private bool IsSearching => SearchText.Trim().Length > 0;

    /// <summary>Opens a chapter or a part by its title (the first match), for tests and links.</summary>
    public void Open(string title)
    {
        SearchText = "";
        var chapter = GuideContent.Chapters.FirstOrDefault(c => c.Title == title);
        if (chapter is not null)
        {
            SelectedItem = _chapterItems[chapter];
            return;
        }

        if (GuideContent.Chapters.FirstOrDefault(c => c.Parts.Any(p => p.Title == title)) is { } owner)
        {
            SelectedItem = _chapterItems[owner];
            SelectedItem = _partItems[owner].First(p => p.Title == title);
        }
    }

    partial void OnSelectedItemChanged(GuideMenuItem? value)
    {
        if (_syncing)
        {
            return;
        }

        if (value is null)
        {
            if (!IsSearching)
            {
                // The list never stays without a page: a click that cleared the selection keeps the page shown
                Select(_openChapter is null ? null : _chapterItems[_openChapter]);
            }

            return;
        }

        if (!IsSearching && value.Chapter is { } chapter && !value.IsPart && chapter != _openChapter)
        {
            ShowChapters(value);
            return;
        }

        ShowContent(value);
    }

    partial void OnSearchTextChanged(string value)
    {
        var query = value.Trim();
        if (query.Length == 0)
        {
            SearchResultText = "";
            ShowChapters(_beforeSearch ?? _chapterItems[GuideContent.Chapters[0]]);
            _beforeSearch = null;
            OnPropertyChanged(nameof(HasNoResults));
            return;
        }

        if (_beforeSearch is null && SelectedItem is { Chapter: not null } shown)
        {
            _beforeSearch = shown;
        }

        var results = GuideContent.Search(query);
        Replace(results.Select(s => new GuideMenuItem(s.Title, null, s)));
        // Open the page with the most matches (the first one on a tie)
        Select(MenuItems.OrderByDescending(i => i.Part!.Topics.Count).FirstOrDefault());
        var count = results.Sum(s => s.Topics.Count);
        SearchResultText = count == 0 ? $"No topic matches \"{query}\"." : count == 1 ? "1 topic found" : $"{count} topics found";
        OnPropertyChanged(nameof(HasNoResults));
    }

    /// <summary>The chapters, with the parts of the chapter of <paramref name="item"/> open under it, and that item shown.</summary>
    private void ShowChapters(GuideMenuItem item)
    {
        _openChapter = item.Chapter;
        var items = new List<GuideMenuItem>();
        foreach (var chapter in GuideContent.Chapters)
        {
            items.Add(_chapterItems[chapter]);
            if (chapter == _openChapter)
            {
                items.AddRange(_partItems[chapter]);
            }
        }

        Replace(items);
        Select(item);
    }

    /// <summary>Changes the menu in place, so the entry kept selected does not flicker away.</summary>
    private void Replace(IEnumerable<GuideMenuItem> items)
    {
        var wanted = items.ToList();
        _syncing = true;
        try
        {
            for (var i = MenuItems.Count - 1; i >= 0; i--)
            {
                if (!wanted.Any(w => ReferenceEquals(w, MenuItems[i])))
                {
                    MenuItems.RemoveAt(i);
                }
            }

            for (var i = 0; i < wanted.Count; i++)
            {
                if (i >= MenuItems.Count || !ReferenceEquals(MenuItems[i], wanted[i]))
                {
                    MenuItems.Insert(i, wanted[i]);
                }
            }

            while (MenuItems.Count > wanted.Count)
            {
                MenuItems.RemoveAt(MenuItems.Count - 1);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void Select(GuideMenuItem? item)
    {
        _syncing = true;
        try
        {
            SelectedItem = item;
        }
        finally
        {
            _syncing = false;
        }

        ShowContent(item);
    }

    private void ShowContent(GuideMenuItem? item)
    {
        switch (item)
        {
            case { Part: { } part }:
                ContentTitle = part.Title;
                Overview = "";
                Topics = part.Topics;
                ChapterParts = [];
                break;
            case { Chapter: { } chapter }:
                ContentTitle = chapter.Title;
                Overview = chapter.Overview;
                Topics = chapter.Topics;
                ChapterParts = IsSearching ? [] : _partItems[chapter];
                break;
            default:
                ContentTitle = "";
                Overview = "";
                Topics = [];
                ChapterParts = [];
                break;
        }
    }
}
