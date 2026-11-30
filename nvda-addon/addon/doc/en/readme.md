# ThaiBraille Studio for NVDA

Translates text from Notepad, Notepad++, Word, web browsers and other applications into Thai braille using the
Thailand Braille Foundation liblouis tables (uncontracted, partly contracted, fully contracted), with Thai word
segmentation so lines break only between words.

## Commands

- **NVDA+Alt+B** translates the selection (or the whole document) and opens the braille preview
- **NVDA+Alt+Shift+B** translates the text on the clipboard
- **NVDA+Alt+O** opens a document — PDF (scanned pages are read with OCR), EPUB, DAISY, Word, web page, image — and translates it, or opens a braille file (BRF, PEF) and shows it as print
- **NVDA+Alt+P** inserts a print page reference `[[หน้า n]]` at the cursor (Notepad, Word, Notepad++, any edit field), suggesting the page after the previous one. When translated, the print page number appears at the top right of each braille page (the braille page number is at the top left), or as a line of dots 3-6 ending with the number, as set in the settings. Change the key in Preferences > Input gestures
- **NVDA+Alt+Shift+H** inserts a running head `[[หัวกระดาษ …]]` at the cursor, used from the next braille page
- In the preview: **F4** changes the layout of the paragraph at the caret (paragraph, flush left, heading, list item, start or join a paragraph)
- **NVDA+Alt+Shift+R** reports a problem to the developer: say what happened; the program version, settings, the selected text with its braille and recent errors are attached, and a filled-in e-mail opens (or Gmail in the browser): just send it
- Gestures can be changed in NVDA menu > Preferences > Input gestures > ThaiBraille Studio

## Braille preview

- The **Braille** field shows exactly the cells that will be embossed; braille displays show the same dots with NVDA's Thai or English tables
- **Enter**, or a routing key followed by Enter: go to the source word in the document
- **Ctrl+D** speaks the dots of the cell at the caret; **Ctrl+P** speaks page, line and cell
- **F2** corrects the word at the caret
- **Words to review** lists words the segmenters disagree on or that are not in the dictionary (underlined with dots 7 and 8 in the preview)
- **Save braille file** writes BRF (embossers), PEF or Unicode braille text

## Correcting a mistranslated word

- **Six keys**: press F D S J K L together and release for one cell (F = dot 1, D = 2, S = 3, J = 4, K = 5, L = 6); Space = blank cell, Backspace = delete; each cell is spoken; works with Thai and English keyboard layouts
- **Correct word**: when the source text or the word break is wrong; use | to separate words, e.g. ถูก|วาง
- **Remember**: this session only, all my documents, or the organisation (needs approval). Corrections match whole words only.

## Requirements

- NVDA 2024.1 or later, Windows 10 (1903) or later
- .NET 8 Runtime (for the bundled BrailleCore program)

Author: Peera Pilarit — GNU GPL v2 — https://github.com/9Peera/BrailleTranslation
