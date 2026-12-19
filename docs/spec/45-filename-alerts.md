# 45 - File name alerts

Purpose: warn the user when a file name contains characters that tend to cause trouble in other software, players, servers or scripts.
The alerts only WARN: they never rename, move or change anything by themselves. Files are renamed only through Rename or "Fix names...", with preview and confirmation (spec/35).

## Default criteria (enabled out of the box)
A file name is flagged if it contains any of:
1. A space (any whitespace, including leading/trailing spaces and non-breaking spaces).
2. An accented or otherwise non-ASCII character (e.g. e with accent, n with tilde, Cyrillic, CJK, emoji). Decomposed accents (base letter + combining mark) count too.
3. A symbol that is not in the allowed set. Default allowed characters: ASCII letters A-Z a-z, digits 0-9, and the three symbols `.` `-` `_`.
Everything else (e.g. `& ( ) [ ] # % @ ! , ; ' + =`) is a "disallowed symbol" unless the user adds it to the allowed set.
What is checked: the full file name including the extension (the dot before the extension is allowed). Folder names are NOT checked by default.

## Customisable criteria (Settings > Filename alerts)
- Master switch: "Enable filename alerts" (default ON), also as the button "Name alerts" in the Toolbar row of the Files window, pressed while on (spec/30; user 2026-11-06, moved from the sidebar by requests 7; same setting). While name alerts are on and the Toolbar row is open (it closes with the Toolbar row, user 2026-11-17; closing it also turns "Show only files with name alerts" off), a row under the toolbar, styled like the search row (user 2026-11-05), holds the filter button "Show only files with name alerts" (text only, no icon) and "Fix names...".
- Each default criterion has its own on/off checkbox: spaces, accents/non-ASCII, disallowed symbols.
- Editable "Allowed symbols" field (default `. - _`), with a reset button. Letters and digits are always allowed unless "accents/non-ASCII" is off, in which case non-ASCII letters are accepted.
- Optional extra criteria, all OFF by default: maximum file name length (number), maximum full path length (number), an "extra forbidden characters" list, and an advanced custom regular expression (validated on entry; an invalid pattern shows an error and is not applied: the last valid pattern stays in force until it is corrected; a pattern that runs out of time on a name, 200 ms, is no longer applied until the rules change, the other checks go on, and the log says so).
- Option "Also check folder names" (default OFF).
- Alert color: RGB picker with a contrast warning under 3.0 on the list background #1E1F22, which does not block (default amber with good contrast on the dark theme).
- "Test a name" box in the settings: type or paste a name and see instantly which criteria it triggers.
- "Reset to defaults" for this section. All settings are saved in the normal settings and travel with Export/Import settings.

## How alerts appear
- A warning icon at the start of the Name cell for flagged rows; the offending characters inside the name are drawn in the alert color (visible spaces shown with a subtle marker).
- Tooltip on the icon lists the reasons ("contains space", "accented character: e", "symbol not allowed: &") and the positions.
- Optional column "Name alerts" (hidden by default, available in View > Columns, placed before Size) showing a short text such as "space, accent".
- A rules change on a list over 5,000 files checks the names on a background thread and then applies the results in one step, so the UI never stalls.
- Spaces typed in "Allowed symbols" are ignored: spaces have their own check box.
- Changing only the alert colour checks no name again. A newer rules change cancels a background check still running.
- Toggle "Show only files with name alerts" and a status-bar counter ("3 files with name alerts"). Converted child rows are checked as well.
  When no file in the list has an alert (user 2026-11-05) the list says "No name alerts: all file names are fine" with "N file names checked: nothing to fix." and a "Show all files" button, not "No files match the filter" (kept for alerts hidden by a search or filter).
- Alerts are never blocking: they do not stop imports, conversions or any action.
- "Fix names..." (in the name alerts row, visible while alerts are on) renames the checked files with one replacement per
  flagged character, after a preview and a confirmation (spec/35).
- Changing the criteria updates all rows live (checking is cheap and runs off the UI thread for large lists).

## Implementation notes
- Pure logic in Core: `FilenameChecker.Check(name, rules)` returns a list of issues (type, character, index). No UI, no I/O. Rules are a serializable, versioned settings model.
- Normalise carefully: check the name as stored (do not silently convert NFD to NFC before checking), but treat both forms as accented.
- Tests (fixtures): plain valid name, spaces (middle/leading/trailing), accents in NFC and NFD, emoji, CJK, `&()[]#%@!,;'+=`, multiple issues in one name, empty name, very long name,
  custom allowed set, invalid regex, each criterion switched off, folder-name option.
- Include names with these cases in the generated test assets so integration and UI tests can see real flagged rows.
