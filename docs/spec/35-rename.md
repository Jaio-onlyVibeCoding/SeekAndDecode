# 35 - Renaming source files

Approved by the user on 2026-11-03. This is the ONLY change the app makes to the user's source media: the file name, in its own
folder. Content is never modified, files are never overwritten, moved to another folder or deleted.

## Ways to rename
- **In the list** (user 2026-11-05: Enter on the selected file, left double click on a file row, or right click > Rename; also Edit > Rename selected file; F2 no longer does it): the file name becomes a text box in its row, with the name selected up to
  the extension (like Explorer). Enter or leaving the box renames; Esc cancels. A refused name (see "Checks") is not renamed and the
  reason shows in a red message over the Render Queue bar (spec/20 "Messages"). Folders are not renamed. A held Enter does not open and commit over and over; a double click on the check box or the arrow keeps its own action; a focused button keeps its own Enter. After a rename in the list or an undo, the selected file stays selected with the focus, so Enter renames it again.
- The message closes by itself after 10 seconds with the seconds left next to Close (user 2026-11-05), or at once with Close; an error stays until Close; a new message starts a new 10 seconds; colours and place in spec/20 "Messages". It is only a UI-thread timer that clears the text: nothing waits for it, and the Close button never takes the keyboard focus, so closing never moves the focus (an edit in the list, shortcuts and dialogs work the same). Details of failures stay in the log.
- **Rename checked files** (toolbar "Rename", Edit > Rename checked files...): a dialog for the checked files shown (the filter
  decides, spec/30), in list order. Simple by default (user 2026-11-03):
  - Basic: one "New name" box (the name without the extension; the extension stays). With one file it starts with the current name;
    with several it starts empty, and a typed name is given to all of them with a number added (name_001, name_002...). Empty = keep the
    current names. A line under the box says what will happen.
  - "Advanced" (collapsed; open when the dialog comes from Fix names) holds the other rules, grouped as Replace text, Add text,
    Clean up, Numbers, Extension. Explicit Numbers settings replace the automatic numbering.
  - Order (several files, basic and Advanced; user 2026-11-03): the numbers follow the order of the preview rows, which starts as the
    list order. A row can be dragged to another place, or selected and moved with the arrow buttons above the preview (to the top, up,
    down, to the bottom; Alt+Up / Alt+Down); "Reset order" goes back to the list order. The renames are planned in this order.
  Rules, applied in this order to the name without the extension, which they never change (user 2026-11-06):
  0. New name (basic mode).
  1. Replacements: one or more "find -> replace with" lines, applied from the top, each on the result of the one before, with arrows to change their order (user 2026-11-06); "Match case"; "Regular expressions" (.NET, `$1` for groups). The in-app
     Guide has a "Regular expressions" section (special characters, repeats, groups, examples); a Core test checks its examples.
  2. Trim spaces: no spaces at both ends, runs of spaces become one (the tooltip says it with an example: "  my   clip .mov" ->
     "my clip.mov"; other spaces stay, use a replacement for them).
  3. Case: keep, lower, UPPER, Title.
  4. Prefix and suffix.
  5. Numbers: from, step, digits (zero padded), at the end or at the start, separator (default "_").
- **Fix names** (toolbar "Fix names..." next to the name alerts buttons, Edit > Fix names of checked files...): the same dialog,
  pre-filled with one replacement per flagged character of the checked files (spec/45): spaces -> "_", accented letters -> the plain
  letter when there is one (e -> e), other flagged characters -> "_". "Match case" is on. The user can change any line. When no
  checked file has a fixable character, a notice says so and no dialog opens.

## Preview and confirmation
- The dialog shows a live preview table: current name, new name, status ("Will be renamed", "No change", or the problem), and a summary
  "N to rename - N unchanged - N problems". Problems are not renamed.
- Each preview row ends with a "-" button (user 2026-11-04): it leaves that file out of the rename and clears its check box in the
  list; the title count, the numbering and the preview update. Removing the last file closes the dialog.
- "Rename..." asks a second time: "Rename N files on disk? Names that already exist are skipped, never overwritten. Edit > Undo last
  rename puts the old names back." Only "Rename on disk" touches files.
- Keyboard (user 2026-11-05): the New name box has the focus when the dialog opens. Enter in a text box or the preview does "Rename..."
  (when something can be renamed); the confirmation then has the focus on "Rename on disk", and Enter there renames. So Enter, Enter
  renames, always with the confirmation: holding the key down does not pass it (a new press is needed). Esc in the confirmation goes back
  to the rules; a focused button or drop-down keeps its own Enter (Back goes back). After a rename the New name box has the focus again.

## Checks
- Not allowed (Invalid): empty name, `< > : " / \ | ? *`, control characters, a name ending with a dot or a space, reserved Windows
  names (CON, PRN, AUX, NUL, COM1-9, LPT1-9), a full path longer than 259 characters, a bad regular expression.
- Duplicate: two files of the batch would get the same name in the same folder, or a new name equals the current name of a file of
  the batch that keeps its name.
- At rename time, on disk: a name that already exists (file or folder) is skipped, never overwritten; a file that is gone, locked, or
  on a read-only folder or share is skipped with the reason. A change of case only (clip.MP4 -> Clip.mp4) is allowed.
- File in use (user 2026-11-04): when Windows refuses the rename because another program keeps the file open (sharing or lock
  violation), the reason names the program through the Windows Restart Manager (read-only query, part of Windows): "Open in Adobe
  Premiere Pro (Premiere.exe): close the file there, then rename again" ("another program" when Windows does not say; at most three
  names, then "and N more"). After the rename that row's Status shows the short text "Open in a program" (the full reason is in its
  tooltip and in the red line under the result; other failures show "Not renamed: <reason>") and the file stays in the rename for a
  new try. A "Task Manager..." button in the dialog opens the Windows Task Manager to find or close that program; the app never closes
  or kills a program itself.

## Running, result, undo
- Renames run on a background thread with an animated indicator and "Renaming: N of M..." (spec/20 Busy feedback); Cancel stops before
  the next file. The dialog cannot be closed while it runs.
- Safe order (user 2026-11-04, Core RenameSequence): a file whose new name is still the current name of another file of the batch waits
  until that file has moved; files that swap names (a cycle) go through a temporary name `~sad-rename-N~<old name>` in the same folder.
  If a file's last step fails it is moved back to its old name (or the result says which temporary name it kept). The list follows the
  moves in the same order. Used for the batch, Undo and renames in the list.
- Result (user 2026-11-04): the dialog STAYS OPEN after a rename, for one continuous workflow: "N files renamed[, N files not renamed]
  [(cancelled)]." with one red line per file not renamed and its reason (cancelled files are not listed as errors), an Undo button
  (also Edit > Undo last rename), and the preview refreshed with the files under their current names, the rules kept, everything still
  editable; the numbering order follows the refreshed list order unless the user had changed it. Undo from the dialog writes its result
  there too. Close ends the workflow.
- Every rename and every failure is written to the log ("Renamed: old -> new", "Not renamed: ... reason").
- The list follows the new names: rows keep their check box, size and type; name alerts are checked again; the sort order is updated.
- Undo last rename (Edit menu, Ctrl+Z on the Files page; user 2026-11-05: several times): renames the files of the newest batch or single rename back to their old
  names, with the same safety rules; pressed again it goes one step further back, up to the last 100 renames (the oldest then goes), only during this session. A file still open in a program stays in the history, so Ctrl+Z after closing it finishes that step; any other failure (file gone, name taken) cannot be retried, is logged and leaves the history; the next Ctrl+Z goes on with the step before.
- Enter and Ctrl+Z work on the Files page, not while typing in a text box and not while a dialog of the page is open.

## Copy and Move (decisions R2-1 (2), R2-8)
- Toolbar row "Copy to..." and "Move to..." (after Convert; Edit > Copy checked files to..., Move checked files to...), enabled with checked
  files: a window for the checked files shown (the filter decides), in list order. Title "Copy 3 checked files" / "Move 1 checked file".
- Target folder: a text box (a full path, local or `\server\share\...`) and Browse...; it starts with the last folder of the session.
  "Name taken": "Leave the file out" (default), "Add a number (name_2)" (first free numbered name, on disk and in the batch, decision R3-1),
  and, only while Settings > Storage > Allow overwriting files is on (decision R2-3), "Replace the file there (deleted for good)". A line
  under it says the setting exists while it is off.
- Preview (Core TransferPlanner; names are checked on disk off the UI thread with a small animated bar): File, Name there, Status:
  "Will be copied" / "Will be moved", "As clip_2.mov", "Replaces the file there (deleted for good)", or why the file is left out:
  "Already in this folder", "Name taken in that folder", "Another file of this batch has the same name", "The new path is longer than 259
  characters", "Used by a conversion in the Render Queue: not moved" (Move only: sources and outputs of waiting or running conversions),
  "Name taken by a file the Render Queue uses: never replaced", "Name taken by another file of this batch". Summary "4 files to move - 1 left out";
  a missing folder: "The folder is not there or cannot be reached."
- Copy... / Move... asks a second time ("Copy 4 files to D:\Delivery?", Move adds "They leave their folder. Undo moves them back.", and how many
  files will be replaced and deleted for good); only "Copy files" / "Move files" touches the disk. Enter, Enter as in Rename; Esc closes.
- Running (Infrastructure FileTransfer): one file at a time off the UI thread, "Copying 2 of 5: clip.mov (35%)..." with an animated bar and Cancel
  (stops at once). A copy is written as `~sad-copy-N~<name>` in the target folder, checked against the size of the original, given the
  original's date, then renamed to its name (replacing a file only when asked); a cancelled or failed copy deletes it. Move on the same disk is
  a rename; across disks it is that copy, then the original is deleted (if the original cannot be deleted the copy stays and the reason says so).
  A running analysis of the files is stopped first. A file open in another program names the program (as Rename) and the window offers Task Manager...
  Every result is logged ("Copied: a -> b", "Moved: a -> b", "Not moved: ... reason").
- The window stays open after a run: the result line ("4 files moved, 1 not moved (cancelled)."), one red line per failure, Undo (Move only),
  and the preview of the files where they are now.
- The list follows: a moved file goes to its new folder (under a listed folder, or as a new top folder) with its check box and dates, and is
  analysed again; a listed file it replaced leaves the list; files converted from it stay listed as ordinary files in their folder. A copy joins
  the list only when its folder is already listed (a listed file it replaced is analysed again).
- Undo last move (the window's Undo, Edit > Undo last move): the files of the newest Move go back to their old paths, never replacing a file;
  pressed again it goes one step further back, up to the last 100 moves of this session. A copy has no Undo. With the window closed, Undo
  opens it to show the progress, Cancel and the result. Files not moved back (open in a program, used by a conversion, cancelled before their
  turn) stay in the history: Undo again retries them.
- Safety checks at run time: files used by the Render Queue are checked again when "Copy files" / "Move files" or Undo runs (the queue may
  have taken one since the preview) and are left out with "Used by a conversion in the Render Queue". A target that is the source itself under
  another path (a mapped or subst drive, `\\localhost\c$`, a share of this PC; same volume serial and file index) is refused ("It is the same
  file"), so replacing it or deleting the original after the copy can never lose the only copy. Any unexpected error deletes the temporary
  copy and the next file still runs. Names starting with `~sad-` (the app's temporary copy and rename files) are never imported, also in
  watched folders.
