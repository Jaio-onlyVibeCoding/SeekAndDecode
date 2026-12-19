namespace SeekAndDecode.Core.Help;

/// <summary>One short entry of the guide: a title, one or two sentences, and the keys when it is a shortcut.</summary>
public sealed record GuideTopic(string Title, string Text, string Keys = "")
{
    public bool HasKeys => Keys.Length > 0;

    /// <summary>Drawn in a box in the accent colour, so it stands out (decision M6-7: Your files are safe).</summary>
    public bool IsHighlighted { get; init; }

    /// <summary>True when every word of the query is in the title, the text or the keys (case-insensitive).</summary>
    public bool Matches(IReadOnlyList<string> words) =>
        words.All(w => Title.Contains(w, StringComparison.OrdinalIgnoreCase)
            || Text.Contains(w, StringComparison.OrdinalIgnoreCase)
            || Keys.Contains(w, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A part of a chapter: an entry of the chapter's submenu, shown alone (decision M6-7).</summary>
public sealed record GuideSection(string Title, IReadOnlyList<GuideTopic> Topics);

/// <summary>
/// A chapter of the guide (decision M6-7): Getting started, the five pages of the sidebar, Settings and Help. Its page shows the overview
/// and its own topics; its parts open in the submenu under it.
/// </summary>
public sealed record GuideChapter(string Title, string Overview, IReadOnlyList<GuideTopic> Topics, IReadOnlyList<GuideSection> Parts);

/// <summary>
/// The in-app guide (spec/20 "Guide"): short and plain. Keep it in step with the features: when a feature or a shortcut changes, change
/// its topic here too (a test checks that every menu shortcut is listed). Explanations may repeat between chapters (decision M6-7).
/// </summary>
public static class GuideContent
{
    public const string ShortcutsTitle = "Keyboard shortcuts";

    private static readonly GuideTopic SafeTopic = new("Your files are safe", "The app never changes the content of your files and never deletes them. "
        + "The only changes it makes are a rename or a move that you confirm, and both can be undone. Converting and saving write new files; an existing file "
        + "is replaced only with Settings > Storage > Allow overwriting files on.") { IsHighlighted = true };

    private static readonly GuideTopic RenderQueueTopic = new("The Render Queue", "Add to queue puts the job in the Render Queue at the bottom of the page, the same queue as "
        + "conversions: Start runs the jobs one at a time, Pause freezes the running one, and the jobs can be reordered and cancelled. When a job is done its file joins the Files list.");

    private static readonly GuideTopic NameTakenTopic = new("Names already taken", "A name already on the disk asks: Rename automatically (name_2) or Skip, with Apply to all. "
        + "Overwrite is offered only with Settings > Storage > Allow overwriting files on. A source file is never replaced.");

    private static readonly GuideChapter[] Written =
    [
        new("Getting started",
            "Seek and Decode lists video, image and audio files, shows their technical values, checks their names, opens them in other programs and "
            + "converts them with ffmpeg. Each page of the sidebar is a tool; here is what each one is for.",
            [
                new("Files and Conversion", "The main page. Drop files or folders on it, or use Import files..., Import folder... and Import path... under it in the sidebar. "
                    + "Each file gets a row, and a background analysis fills in its codec, resolution, frame rate and the other columns. "
                    + "Check files and use the Toolbar to rename, convert, copy, move, compare or export them. Search and Filter narrow the list, highlight rules colour the "
                    + "files you accept or reject, watched folders keep folders in the list by themselves, and the Render Queue at the bottom converts the files."),
                SafeTopic,
                new("Pixelmap Builder", "Test pictures for LED walls (Display) and for projector screens with soft-edge overlaps (Screen), saved as PNG."),
                new("Slideshow Builder", "Joins videos, images and sounds one after the other into one video or audio file, with fades, crossfades and gaps."),
                new("Cutter", "Keeps parts of one video or audio file and joins them into a new file. The file itself is never changed."),
                new("Timecoder", "Generate writes timecode (LTC) audio files; Read tells which timecode a file carries."),
                new("Settings", "Every option of the app, in sections. File > Export settings... takes them to another PC."),
                new("Help", "This Guide, Bug Report and Diagnostics are at the bottom of the sidebar; About and licenses is in the Help menu.", "F1"),
                new("The sidebar", "The button at the top makes the sidebar narrow: only the icons show, with their names as tooltips. Under the open page the sidebar shows that page's own buttons.", "Ctrl+B"),
                new("Pages from the keyboard", "Ctrl+1 Files and Conversion, Ctrl+2 Pixelmap Builder, Ctrl+5 Slideshow Builder, Ctrl+6 Cutter, Ctrl+4 Timecoder. "
                    + "Ctrl+3 shows or hides the Render Queue.", "Ctrl+1 / Ctrl+2 / Ctrl+4 / Ctrl+5 / Ctrl+6"),
                new("Messages", "After an action a short message appears at the bottom: green when it worked, amber for a warning, red for an error. It closes by itself after "
                    + "10 seconds; an error stays until you press Close. The log keeps every message."),
            ],
            []),

        new("Files and Conversion",
            "Import files and folders, read their technical values and work on the files you check. The list shows one row per file; the columns fill in "
            + "while the files are analysed in the background. The Toolbar acts on the checked files, Search and Filter choose which files are shown, "
            + "highlight rules mark the files you accept, and the Render Queue panel at the bottom converts them. Watched folders keep the list up to date by themselves.",
            [SafeTopic],
            [
                new("Importing files",
                [
                    new("Drag and drop", "Drag files, folders or both onto the page. Folders are read with all their subfolders."),
                    new("Import files...", "In the sidebar under Files and Conversion, or File > Import files...: the Windows file window.", "Ctrl+O"),
                    new("Import folder...", "In the sidebar, or File > Import folder...: one or more folders and everything inside them."),
                    new("Import path...", "In the sidebar, or File > Import path...: type or paste a path, also a network folder such as \\\\server\\share. "
                        + "Saved servers and Saved paths, above the Path box, fill it in; Save path keeps a path, Remove deletes the picked one."),
                    new("Network folders", "A share that asks for a login opens the normal Windows login window. Save the login in Settings > Network shares."),
                    new("Skipped files", "Files that cannot be read or are not media are skipped: the status bar counts them and Details lists them with the reason."),
                    new("Duplicates", "A file already in the list is not added again."),
                ]),
                new("The list",
                [
                    new("Folders", "Each imported folder is a group with its subfolders. The arrow, or Left and Right, opens and closes a folder; the icon at the top of the list "
                        + "opens or closes them all (also in the Edit menu).", "Left / Right"),
                    new("Views of the list", "The drop-down at the top of the list, right of Watch folders: Full Path (the folder tree), File folders (only the folders that hold files), "
                        + "Files only, Selected (checked files first), By group (divided by the groups of Accepted files) and WF updates (new files of watched folders)."),
                    new("Sort", "Click a column title: lowest first, again highest first, again the original order. Files sort inside their folder; use Files only to sort them all together."),
                    new("Columns", "View > Columns, or a right click on the titles, turns columns on and off. Drag the edge of a title to resize it (double click fits it), "
                        + "drag a title to move it. Reset columns brings back the first set."),
                    new("Lock columns", "Right click a title: Lock Left keeps that column and the ones at its left in place when the list scrolls sideways; Lock Right moves the column "
                        + "next to Actions and keeps it there. Unlock columns, in the same menu, removes the locks."),
                    new("Copy", "Right click a row: Copy and the column name copies one value; Copy name, Copy full path, and Copy row (every column shown, ready for a spreadsheet). "
                        + "Most other texts of the app offer Copy too."),
                    new("Remove from list", "The Toolbar button or Edit > Remove checked from list... takes the checked files out of the list. It asks first; nothing is deleted from disk.", "Delete"),
                    new("Clear list", "At the top right: removes every file from the list except those of watched folders. It asks first; nothing is deleted from disk."),
                ]),
                new("Technical values",
                [
                    new("Analysis", "After an import the files are analysed in the background; the status bar shows Analysing N of M files. Stop ends it at once: "
                        + "what was read stays, the rest can be read later with Analyse selected."),
                    new("Empty, - and ?", "A dash means the file has no such value (an audio file has no resolution). Empty means not known yet, or the file could not be read. "
                        + "? means the metadata cannot tell (alpha on NotchLC)."),
                    new("Marks in the Name column", "A red icon: the file could not be read. A yellow clock: no answer in time, often only slow. Hold the mouse over it for the reason. "
                        + "A ~ before a value means it was calculated, not read."),
                    new("Sizes, dates and durations", "Sizes are cut, not rounded, in units of 1024, like Windows Explorer. Date modified and Date created are off at first (View > Columns). "
                        + "Duration is hh:mm:ss; hold the mouse over a value for the exact one."),
                    new("Aspect ratio", "The exact ratio of the picture; hold the mouse over it for the decimal and the nearest standard shape."),
                    new("Analyse again", "Analyse selected (Toolbar or Edit menu) reads the checked files again from the disk; Analyse again in the right click menu does it for one row or folder. "
                        + "Saved results are not used."),
                    new("Saved analysis results", "Settings > Storage > Save analysis cache keeps the results, so a file imported again is not read again while its path, size and date stay the same."),
                    new("Network disks", "Files on network disks are analysed 2 to 4 at a time. Settings > Network shares > Force analysis timeout sets how long they may take to answer."),
                ]),
                new("Checking files",
                [
                    new("Check a file", "Click its check box, or select the row and press Space. A folder check box checks all its files.", "Space"),
                    new("Partly checked folders", "A dash in the box and a count next to the name (2/5) mean only some files are checked. Click the box to check them all."),
                    new("Check a range", "Check a row, then Shift + click another box: every row in between gets the same state.", "Shift+Click / Shift+Space"),
                    new("Check all", "Checks every file shown.", "Ctrl+A"),
                    new("Uncheck all", "Unchecks every file shown.", "Ctrl+Shift+A"),
                    new("Invert checks", "Edit > Invert checks swaps checked and unchecked files."),
                    new("Only the files shown", "While a filter hides files, the check commands and Remove act only on the files shown."),
                ]),
                new("Search and filter",
                [
                    new("Quick search", "Type in Search names, at the top of the page, to show only the names that contain the text; * and ? are wildcards (clip_*.mov). "
                        + "Tick Folders to search folder names too.", "Ctrl+F"),
                    new("Advanced filter", "Filter opens conditions on name, size, type, name alerts, check marks and every technical value. Choose Match all conditions or "
                        + "Match any condition; Show files that do not match inverts the result. In a text value * means any characters: Video codec is NotchLC*."),
                    new("Values not known yet", "A condition on a technical value leaves out the files whose value is not known yet; they are counted next to Showing N of M files."),
                    new("Writing values", "Sizes like 700 MB or 1.5 GB; decimals with a dot (29.97); a comma only for thousands (1,920)."),
                    new("Saved filters", "Type a name and press Save filter; pick it again from Saved filters. Delete removes it."),
                    new("Clear", "Clear, next to Filter, empties the search and the conditions. Clear list, at the top right, is different: it empties the list."),
                ]),
                new("Accepted files and highlights",
                [
                    new("Accepted files", "Settings > Highlight rules > Accepted files: groups of rules, each with a colour. A file that matches a group takes its colour; "
                        + "with an active group, a file in no group is rejected and its row turns red (hold the mouse over it for why)."),
                    new("How rules combine", "Rules on different columns must all match; rules on the same column are alternatives. The Master group's rules apply to every group."),
                    new("Field rules", "Settings > Highlight rules > Field rules colours single values, for example HAP Q in blue."),
                    new("By group", "The By group view divides the files by group, then Rejected and Not decided."),
                    new("Export selected and Export group", "Export list, in the Toolbar row: Copy list copies the checked files (or the files by group) with the columns shown; "
                        + "Save .csv... saves them as a table for Excel."),
                    new("Export rejected", "Export list > Export rejected: Copy list copies each rejected file with its reasons; Save .csv... saves name, actual value and required value."),
                ]),
                new("Toolbar",
                [
                    new("The Toolbar row", "The Toolbar button, first at the top of the list, opens a row of icons for the checked files. Hold the mouse over an icon for its name and what it does."),
                    new("Names", "Rename (the T), Name alerts (the triangle, pressed while on) and Versioning (the stacked layers)."),
                    new("Files on disk", "Convert (the two arrows), Add to Slideshow, Copy to... (two sheets) and Move to... (arrow into a folder)."),
                    new("Look and list", "Compare frames (two pictures), Analyse selected (the lens), Remove from list (the list with a cross) and Export list."),
                ]),
                new("Name alerts",
                [
                    new("What they are", "Names with characters that may cause trouble in other software (spaces, accents, symbols, very long names) get a warning icon and the characters are coloured."),
                    new("On and off", "Name alerts in the Toolbar turns them on or off. Settings > Filename alerts chooses what is flagged; Test a name there shows what a name triggers."),
                    new("Only files with alerts", "While alerts are on, a row has Show only files with name alerts and Fix names...; the status bar counts the files with alerts."),
                    new("Fix names", "Fix names... renames the checked files, replacing each flagged character (space becomes _). A preview comes first."),
                    new("Name alerts column", "View > Columns > Name alerts lists the problems of each name."),
                ]),
                new("Renaming files",
                [
                    new("Rename one file", "Select it and press Enter, double click it, or right click > Rename. Type the name and press Enter; Esc cancels.", "Enter"),
                    new("Rename checked files", "Rename in the Toolbar opens a window with the New name and a preview; several files get numbers (name_001). The extension stays."),
                    new("Advanced", "Replace text, prefix, suffix, case, Trim spaces and numbering. Replace lines apply from the top; the arrows change their order."),
                    new("Order of the files", "Numbers follow the order of the preview: drag a file, or use the arrows. Reset order goes back to the list order.", "Alt+Up / Alt+Down"),
                    new("Confirm", "Enter asks for the confirmation, Enter again renames. A name that already exists is skipped, never overwritten."),
                    new("After renaming", "The window stays open with the result; Undo puts the old names back. The - at the end of a row leaves that file out."),
                    new("File open in another program", "Such a file cannot be renamed: its Status names the program. Close the file there; Task Manager... helps to find it."),
                    new("Undo", "Edit > Undo last rename puts the old names back, up to the last 100 renames of this session.", "Ctrl+Z"),
                ]),
                new("Regular expressions",
                [
                    new("What they are", "In Rename > Advanced > Replace text, tick Regular expressions: Find becomes a pattern that can match many names. "
                        + "The filter has Name matches regular expression too."),
                    new("Special characters", ". any character - \\d a digit - \\w a letter, digit or _ - \\s a space - [abc] one of a, b, c - ^ start - $ end. "
                        + "\\ before a special character finds it literally (\\. is a dot)."),
                    new("Repeats", "* zero or more - + one or more - ? optional - {3} exactly 3 - {2,4} from 2 to 4."),
                    new("Groups and $1", "Round brackets keep a part; in Replace with, $1 is the first group. Find (\\w+)_(\\d+), Replace with $2_$1: clip_01 becomes 01_clip."),
                    new("Examples", "Remove numbers: Find \\d+. Spaces to _: Find \\s+. Only safe characters: Find [^A-Za-z0-9_.-], Replace with _."),
                ]),
                new("Copying and moving files",
                [
                    new("Copy to... and Move to...", "In the Toolbar or the Edit menu: type the target folder or Browse..., check the preview, press Copy... or Move..., then confirm. "
                        + "Enter presses the button, then confirms.", "Enter"),
                    new("Name taken", "Leave the file out (the default) or Add a number; Replace the file there only with Allow overwriting files on. "
                        + "A file a conversion uses is neither moved away nor replaced."),
                    new("Safe copies", "A copy gets its real name only when complete; Cancel stops at once and leaves no half file."),
                    new("The list follows", "Moved files move in the list too and are analysed again. Copies join the list when their folder is in it."),
                    new("Undo a move", "Undo in the window, or Edit > Undo last move, moves the files back, up to the last 100 moves of this session. A copy has no Undo."),
                ]),
                new("Versioning",
                [
                    new("What it does", "Versioning in the Toolbar finds names that differ only by a version tag at the end (clip_v001.mov, clip_v002.mov) and checks the older ones, "
                        + "so you can remove, move or copy them. Two files with the same number get an alert."),
                    new("Settings", "Settings > Versioning: the tag before the number (_v), the endings that may follow it, extensions kept apart, Across folders, and whether the older "
                        + "or only the latest versions are checked. Try a name there to see what it finds."),
                ]),
                new("Watch folders",
                [
                    new("What it does", "A watched folder keeps its files in the list by itself: new files come into the list, deleted ones go out, changed ones are analysed again. "
                        + "The Watch folders button, right of Toolbar, opens the panel; its number counts the new files."),
                    new("Add folder...", "Choose one or more folders: their files come into the list at once. A folder inside a watched one is refused; at most 50 folders."),
                    new("Watching and Stopped", "Watching (green) follows the changes; network folders are also read every 60 seconds. Stopped (red) changes only with Refresh. "
                        + "Not reachable (amber) is tried again every minute."),
                    new("Numbers and history", "Each folder is WF1, WF2...; the Log WF buttons in the menu bar show its history (Added, Gone, Changed), the last 1000 events."),
                    new("New files", "A new file has a bar at its left until you select it, or Mark all seen. An hourglass means it is still being copied."),
                    new("Subfolders and Notify", "Subfolders watches the folders inside; Notify shows a Windows notification for new files."),
                    new("Remove a folder", "The bin stops watching and asks: Remove from list or Keep in list. Nothing is deleted from disk."),
                ]),
                new("Opening in other programs",
                [
                    new("Actions column", "At the right edge of the list: Show in Explorer, Open in MediaInfo, Open in player, Inspect frames, Add to Slideshow, Send to Cutter, Convert. "
                        + "The same actions are in the right click menu (there Add checked to Slideshow takes the checked files). The > on its title closes the column."),
                    new("Player", "Files open in the bundled mpv, in its own window. It asks first when more than 5 player windows would be open."),
                    new("Player keys", "Space pauses, F or double click goes full screen, Left and Right step one frame, Up and Down jump one minute."),
                    new("Player buttons", "The arrows at the top left play the file above or below in the list; < and > and the mouse side buttons do the same, Enter plays the next file. "
                        + "At the right: 1:1, loop, first and last frame, alpha on and off."),
                    new("Other players", "Settings > Players and MediaInfo chooses another player, one per extension, or another MediaInfo."),
                ]),
                new("Frame viewer",
                [
                    new("Open it", "Inspect frames on a row shows a video or image one frame at a time, exactly as decoded. Compare frames in the Toolbar opens two checked files as A and B."),
                    new("Move frame by frame", "Home first frame, Left previous, Right next, End last; hold an arrow to keep going.", "Home / Left / Right / End"),
                    new("Go to", "Type a time and press Enter: 00:02:50, or seconds alone (250 is 2 min 50 s). f and a number goes to a frame (f250)."),
                    new("Zoom and alpha", "Fit or 1:1; the wheel zooms, a drag moves. Alpha over checkerboard and Alpha mask show the transparency."),
                    new("A and B", "Side by side or Difference (identical pixels black). Linked moves both to the same moment; turn it off to move them apart."),
                    new("View on list", "View on list A or B selects that file in the main window."),
                    new("Export PNG", "Export PNG... saves the frame shown (or B, both, side by side, the difference) at full quality; nothing is overwritten. "
                        + "Open folder shows the saved file.", "Ctrl+E"),
                    new("Full screen", "F11 fills the monitor; Esc closes the panels, then leaves full screen.", "F11 / Esc"),
                ]),
                new("Convert files",
                [
                    new("Load files", "Convert on a row, in its right click menu, or in the Toolbar for the checked files: they join the list of the Render Queue panel. "
                        + "A warning icon marks a file that cannot be converted with these choices."),
                    new("Target and options", "Choose what videos, images and audio become: HAP, HAP Alpha, HAP Q, ProRes, MP4 (H.264 or H.265), WAV, PNG or TIFF. "
                        + "The options follow: HAP chunks, quality, ProRes profile, frame rate, audio tracks."),
                    new("HAP chunks", "Cut each frame into bands that a player can decode on several cores; 4 to 16 suits large videos. Off, files get 1 chunk."),
                    new("Where the files go", "Next to the source by default. Untick Source folder to type a folder or choose one; Suffix adds text before the extension. "
                        + "A file is called name.ext.part until it is complete."),
                    NameTakenTopic,
                    new("The queue", "Add to queue puts jobs in the queue; Start runs them one at a time, Pause freezes the running one. Drag jobs or use the arrows to reorder them; "
                        + "the bin and the cancel buttons ask first.", "Alt+Up / Alt+Down / Delete"),
                    new("Render Queue panel", "Ctrl+3 or the arrow at the left of the bottom bar shows or hides the panel, on every page that has it.", "Ctrl+3"),
                    new("Converted files", "A converted file appears in the list under its source, with a tag (HAP Q, MP4 Standard...)."),
                    new("Sounds and sleep", "A sound plays when the queue finishes or a job fails (Settings > Notifications). Windows does not sleep while jobs run."),
                    new("Saving is refused", "Windows Security may block saving into Documents, Pictures or Videos (Controlled folder access): allow the app there, or save elsewhere."),
                ]),
            ]),

        new("Pixelmap Builder",
            "Test pictures for video walls, saved as PNG. Display builds grids for LED displays made of tiles; Screen plans a screen made of several projectors with "
            + "soft-edge overlaps and saves the canvas, what each projector shows and the blend masks. Choose the tool under Pixelmap Builder in the sidebar.",
            [],
            [
                new("Display Builder",
                [
                    new("What it makes", "Test grids for LED displays: the preview of the selected display on top, then the shared settings, the table of displays and the save buttons."),
                    new("Displays table", "One row per display: tile size, columns and rows, name, background and what is drawn (Grid, IDs, Name, Circle, Cross, Logo, Stats). "
                        + "Click a row to show it, click a value to change it. A red mark means a problem, listed under the preview."),
                    new("Add, Duplicate, Delete", "Add a display after the selected one, copy it, or delete it (it asks first)."),
                    new("Backgrounds and colours", "Colour tiles, rainbow, RGB, checker, ramps, black or a solid colour. Every swatch opens the Windows colour window."),
                    new("Logos", "Tick Logo Corner or Logo Centre and choose an image; the % next to it sets its size."),
                    new("Data", "With Stats the display shows resolution, tiles, size in metres and pixel pitch (fill in the tile mm for the last two)."),
                    new("Save as PNG", "Save Display As..., Save Canvas As... (all displays side by side) or Save All Displays... (one PNG each). "
                        + "A taken name gets a number unless Allow overwriting files is on. Show in folder opens the folder of the last save."),
                    new("Preview zoom", "Fit or 1:1; the wheel zooms, a drag moves."),
                ]),
                new("Screen Builder",
                [
                    new("What it makes", "Plans a screen of projectors with soft-edge overlaps and makes its test pictures. It does not calibrate or warp: that is the media server's job."),
                    new("Projector and array", "Choose the projector size (Portrait turns it) and how many across and down; they are numbered P1, P2... from the top left."),
                    new("Overlap", "Type the overlaps, or Fit to target canvas to type the canvas and get the overlaps. Under 10% or over 25% gets a warning."),
                    new("Background and overlays", "Zones shows where one, two or four projectors overlap; the check boxes draw IDs, outlines, blend centres, crosses, the grid and the data."),
                    new("Blend masks", "Save Masks... writes a greyscale ramp per projector for players that cannot soft-edge; Gamma 2.2 suits most projectors."),
                    new("Save as PNG", "Save Canvas As..., Save Projectors... (each projector at its own size) and Save Masks...; names taken as in the Display Builder. "
                        + "Show in folder opens the folder of the last save."),
                ]),
            ]),

        new("Slideshow Builder",
            "Joins video, image and audio files one after the other into one video file (HAP, ProRes, MP4) or one audio file (WAV, MP3, AAC), with fades, crossfades "
            + "and gaps. Add files, set the Sequence values every item gets, give single items their own values, choose the output and add the job to the Render Queue.",
            [],
            [
                new("Adding files",
                [
                    new("Add files", "Drop files on the table, press Add files..., or on the Files page use Add to Slideshow (Toolbar, right click menu or the Actions column). "
                        + "The same file can come several times."),
                    new("Order", "Drag a row, or Alt+Up and Alt+Down; the minus at the end of a row, or Delete, removes it. Clear empties the table.", "Alt+Up / Alt+Down / Delete"),
                    new("The table", "Each row shows its length, its start in the output and its first problem in red. Times are hh:mm:ss:ff at the output frame rate."),
                ]),
                new("Sequence and own settings",
                [
                    new("Sequence", "Image duration, Fade in and Fade out, Crossfade (two items overlap) and its shape, Gap, Fill and Fades to: the values every item gets."),
                    new("Own settings", "Select a row and tick a field in Own settings to give that item its own value; untick it to go back to the Sequence value."),
                    new("Whole frames", "Times go to whole frames so picture and sound stay together; a grey note says when a value was rounded."),
                ]),
                new("Output",
                [
                    new("Video or audio", "Video: canvas size, frame rate, background or Transparent, codec, embedded audio. Audio: format, quality, sample rate."),
                    new("Transparency", "HAP Alpha and ProRes 4444 keep transparency and tick Transparent; another codec gets black."),
                    new("Folder, name and presets", "Browse... chooses the folder; the name is proposed. Presets > Save as preset... keeps the settings; rename and delete them in Settings > Slideshow."),
                    NameTakenTopic,
                    RenderQueueTopic,
                ]),
            ]),

        new("Cutter",
            "Trims one video or audio file: mark the parts to keep, from the head, the tail or the middle, in any order, and export them joined into one file or each "
            + "as its own file. The file itself is never changed; the new file joins the Files list under its source.",
            [],
            [
                new("Opening and moving",
                [
                    new("Open a file", "Drop it on the page, press Open..., or Send to Cutter on the Files page (the scissors). Close empties the page."),
                    new("Moving around", "Click or drag on the bar, or type in Go to. Left and Right step one frame (sound: 10 ms), Shift one second, Home and End the ends.",
                        "Left / Right, Shift+Left / Shift+Right, Home / End"),
                    new("Times", "hh:mm:ss:ff; digits alone fill from the right, so 500 is 00:00:05:00 (the Frame viewer reads 250 as 2 min 50 s instead). f250 goes to frame 250."),
                    new("Zoom", "+ and - zoom around the cursor, Ctrl+wheel around the pointer, Fit shows the whole file.", "Ctrl+wheel"),
                    new("Hearing the sound", "Hold Left or Right on a waveform to hear the sound in that direction. For a video tick Waveform first. "
                        + "This is the only place where the app plays the sound of a file."),
                ]),
                new("Marking parts",
                [
                    new("In and Out", "I at the start of a part, O at its end: the part goes in the table and on the bar. Escape forgets an unused mark.", "I / O / Escape"),
                    new("Remove mode", "I and O mark a section to take out of the parts."),
                    new("The parts table", "Parts are joined in table order: drag a row or use Alt+Up and Alt+Down. Delete or the minus removes a part, Clear removes them all.",
                        "Alt+Up / Alt+Down / Delete"),
                    new("Typing a time", "Click Start, End or Length of the selected row to type a time; Enter applies it, Escape leaves it. A time that does not fit turns red.", "Enter / Escape"),
                ]),
                new("Joins and export",
                [
                    new("Joins", "Fade in and Fade out at the ends of the result; between parts Cut, Crossfade or Fade out + fade in. Join after gives one join its own kind."),
                    new("Format", "Same as source keeps the codecs where it can; untick it to choose a codec and quality."),
                    new("Export options", "Each part as its own file, Audio only, All audio tracks. The file goes in the source folder with the Suffix (_cut), or in a folder you choose."),
                    new("Preview in player", "Plays the kept parts in mpv straight from the file; joins play as plain cuts."),
                    NameTakenTopic,
                    RenderQueueTopic,
                ]),
            ]),

        new("Timecoder",
            "Two tools for SMPTE linear timecode (LTC), chosen under Timecoder in the sidebar. Generate writes LTC as a Broadcast WAV file, an audio track that carries "
            + "the time; Read tells which LTC a video or audio file carries and the timecode at its very first sample.",
            [],
            [
                new("Generate",
                [
                    new("Frame rate", "23.976, 24, 25, 29.97 NDF, 29.97 DF or 30. Drop frame (DF) skips frame numbers so the timecode follows the clock; it is written with ;."),
                    new("Start, Duration and End", "Type the start as hh:mm:ss:ff or digits (1000000 is 01:00:00:00); then the Duration, or the End frame. A wrong value turns red."),
                    new("Output folder and name", "Browse... chooses the folder; the name is proposed from the values until you type your own, and Reset name brings it back."),
                    new("Batch", "Several files in one go: Files says how many, Offset how far apart they start. An amber line warns when they overlap."),
                    new("Advanced", "Sample rate, bit depth, Mono or Stereo, level and user bits. The defaults suit most devices."),
                    NameTakenTopic,
                    RenderQueueTopic,
                ]),
                new("Read",
                [
                    new("Read a file", "Drop a file or press Browse..., choose the audio track (and Left, Right or L+R mix), then Read. The file is never changed."),
                    new("Start of file", "The timecode at the first sample and how far into that frame it is, with the measured frame rate, drop frame, user bits and level."),
                    new("Declared timecode", "The start the file declares (Broadcast WAV, MOV, MXF) and its difference from the start read."),
                    new("Segments", "Every continuous part of the LTC and what ends it: Jump, No signal, Direction change or End of file. Copy report copies everything."),
                ]),
            ]),

        new("Settings",
            "Every option of the app, divided into sections: Storage, Highlight rules, Filename alerts, Filter fields, Versioning, Slideshow, Network shares, "
            + "Players and MediaInfo, Notifications, Appearance and Reset. Changes apply at once and are saved by themselves.",
            [],
            [
                new("Moving around",
                [
                    new("Go to a section", "The menu at the right jumps to a section and opens it. Expand all / Collapse all opens or closes every section; Storage and Reset stay open."),
                    new("Coming back", "The page keeps its place while the app is open: back on Settings you see what you saw before."),
                ]),
                new("Storage",
                [
                    new("Save analysis cache", "Keeps the analysis results between sessions; Delete Cache deletes them, never your files."),
                    new("Keep the analysis of watched folders between sessions", "On by default; Delete Watch Cache deletes it."),
                    new("Allow overwriting files", "Off by default: a taken name gets a number. On: you can choose Overwrite, and the replaced file is deleted for good. "
                        + "The source of a conversion is never replaced."),
                ]),
                new("Highlight rules",
                [
                    new("Accepted files", "Groups of rules, each with a name and a colour; the Master group's rules apply to every group. On turns a group on or off, Up and Down order them."),
                    new("Field rules", "Rules that colour single values; when several match, the first wins."),
                ]),
                new("Filename alerts",
                [
                    new("What is flagged", "Spaces, accents and other characters, symbols not allowed, long names and paths, and your own pattern, in the colour you choose."),
                    new("Test a name", "Type a name at the end of the section to see what it triggers."),
                ]),
                new("Filter fields",
                [
                    new("Filter fields", "The fields offered when you add a filter condition. A saved filter keeps working when one of its fields is turned off."),
                ]),
                new("Versioning",
                [
                    new("Versioning", "The tag before the version number, the endings after it, extensions kept apart, Across folders and case. Try a name to see what it finds."),
                ]),
                new("Slideshow",
                [
                    new("Presets", "Rename or delete the presets saved in the Slideshow Builder."),
                ]),
                new("Network shares",
                [
                    new("Saved logins", "Saves a server login in Windows Credential Manager. Test connection checks it, Ping connection opens a ping window."),
                    new("Force analysis timeout on network disks", "Off by default (30 seconds): sets from 0 to 50 seconds how long a network file may take to answer. At 0 those files wait."),
                ]),
                new("Players and MediaInfo",
                [
                    new("Players", "The default player (the bundled mpv), a player per extension, or none for an extension. Reset to defaults goes back to mpv."),
                    new("MediaInfo", "Another MediaInfo; with none set the one installed on this PC is used, otherwise the bundled one."),
                ]),
                new("Notifications",
                [
                    new("Sounds", "Play sound when the queue finishes, after each file, or for new files in watched folders; Use default sound or your own WAV, Test plays it."),
                ]),
                new("Appearance",
                [
                    new("Theme colour", "Follow Windows accent colour, or Custom colour from the palette or a Hex value: it colours the sidebar artwork, check marks, switches and selection."),
                ]),
                new("Reset",
                [
                    new("Reset to defaults...", "Restores every setting (the old ones are kept as a backup) but keeps the saved servers and the watched folders."),
                ]),
            ]),

        new("Help",
            "Settings to another PC, the log and the diagnostics, the bug report, what to do when Windows blocks a program, and the keyboard shortcuts.",
            [],
            [
                new("Export and import settings",
                [
                    new("Export settings...", "File > Export settings... saves every setting to SeekAndDecode-settings.json next to the exe. Window places and network passwords stay out."),
                    new("Import settings...", "File > Import settings... shows the file's settings in groups: the arrow opens a group, Expand all / Collapse all opens or closes them all, "
                        + "Check all and Uncheck all set every box. Allow overwriting files is never checked by itself. Grey items are the same as now; new marks what this PC lacks."),
                    new("After the import", "Import asks Yes or No, then lists the programs and folders not found on this PC; Open Settings goes there."),
                    new("Undo settings import", "Undo import in the summary, or File > Undo settings import until the app closes, puts the settings back as they were."),
                ]),
                new("Log and Diagnostics",
                [
                    new("Log", "The Log button at the right of the menu bar shows the app log above the page; filter it or search it. Detach moves it to its own window."),
                    new("Diagnostics", "Help > Diagnostics: versions, the ffmpeg check and the app folders. Run self-check again checks ffmpeg again; Open logs folder and Open data folder show those folders."),
                ]),
                new("Bug Report",
                [
                    new("Bug Report", "Help > Report a bug... or the sidebar. Fill in the form and press Save report: a file is saved on this PC with the technical details. "
                        + "Add the last lines of the app log helps a lot. Open reports folder shows the files, New report starts again."),
                    new("Send the report", "Nothing is sent automatically: Copy address copies the developer's email, then send the saved file from your email program."),
                ]),
                new("If Windows blocks a program",
                [
                    new("ffmpeg blocked", "When Windows Security stops ffmpeg, a window and the status bar say so. Allow it in Windows Security > Protection history, then Help > Diagnostics > Run self-check again."),
                    new("The app blocked", "On \"Windows protected your PC\" choose More info > Run anyway; Smart App Control, when on, blocks the app until it is turned off."),
                ]),
            ]),
    ];

    /// <summary>The chapters in the order of the side menu; Help ends with the Keyboard shortcuts part.</summary>
    public static IReadOnlyList<GuideChapter> Chapters { get; } = WithShortcuts(Written);

    /// <summary>Every page of text: each chapter's own topics (under its title) and every part. Search and the shortcut list read these.</summary>
    public static IReadOnlyList<GuideSection> Sections { get; } =
        [.. Chapters.SelectMany(c => c.Topics.Count > 0 ? [new GuideSection(c.Title, c.Topics), .. c.Parts] : c.Parts)];

    /// <summary>Every shortcut of the guide once, for the "Keyboard shortcuts" part.</summary>
    public static IReadOnlyList<GuideTopic> Shortcuts { get; } = ShortcutsOf(Written);

    private static List<GuideTopic> ShortcutsOf(IEnumerable<GuideChapter> chapters) =>
        [.. chapters.SelectMany(c => c.Topics.Concat(c.Parts.SelectMany(p => p.Topics))).Where(t => t.HasKeys).DistinctBy(t => (t.Title, t.Keys))];

    private static GuideChapter[] WithShortcuts(GuideChapter[] chapters) =>
        [.. chapters.Select(c => c.Title == "Help" ? c with { Parts = [.. c.Parts, new GuideSection(ShortcutsTitle, ShortcutsOf(chapters))] } : c)];

    /// <summary>
    /// Pages with the topics that match <paramref name="query"/> (every word must match). A page whose title matches keeps all its
    /// topics. An empty query returns everything.
    /// </summary>
    public static IReadOnlyList<GuideSection> Search(string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return Sections;
        }

        return [.. Sections
            .Where(s => s.Title != ShortcutsTitle) // its topics are found in their own pages
            .Select(s => words.All(w => s.Title.Contains(w, StringComparison.OrdinalIgnoreCase))
                ? s
                : s with { Topics = [.. s.Topics.Where(t => t.Matches(words))] })
            .Where(s => s.Topics.Count > 0)];
    }
}
