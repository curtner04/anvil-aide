Tech tree glyph templates (Anvil Aide, src\Tree)

Where the templates live
  The glyph shapes are EMBEDDED in the program: src\Tree\GlyphData.cs (generated, one entry per character and sub-pixel
  variant, '#' = white glyph fill). Nothing is loaded from disk at run time, so the reader works in the app, in the tests
  and in any install layout. glyphs.png (in this folder) draws every embedded variant for review.

What a template is
  The level labels ("0/5" .. "4/5", "0/1", "Max") are white glyphs inside a thick black outline. The reader takes the white
  pixels of the label box that are not connected to the box border (the glyph fill), splits them into connected pieces (one per
  glyph) and compares each piece with the templates by intersection over union (best of +/-1 px shifts).
  Characters present: 0 1 2 3 4 5 / M a x. The digits 6-9 have never been seen (every node maximum seen is 1 or 5); a label that
  needs them is reported unreadable (never guessed). To add one: capture a tree page that shows it, add the capture to
  research\tree-fixtures\, regenerate the entries (keep the one-entry-per-variant format) and extend the label test.

Sources of the templates (all 1080x1920 game frames)
  research\captures\31-tech-power-top.png, 32-tech-power-scroll1.png, research\scroll\s00..s07.png (Power tree 0/5, 1/5, 2/5, 3/5, Max)
  and four older captures of the retired FM app, copied to research\tree-fixtures\ because they are the only frames that show other values:
    fm-forge-page1.png        0/1 (a node with maximum 1)
    fm-power-4of5.png         4/5
    fm-power-researching.png  the dark timer bar under a node while it researches
    fm-power-complete.png     the red badge and the "Complete" bar
    fm-forge-page0.png        Forge tree columns (x 375/540/705, brown nodes with and without star)
    fm-spt-page.png           Skills/Pets/Tech tree (coloured icons on grey nodes)
  The fixtures are test inputs, not part of the app; they live in research\tree-fixtures (moved 2026-11-05).

Node look (detector facts, measured)
  circle outer radius 61.5 px, black outline about 5 px; rim colour brown (125,57,32) = unlocked, green (36,107,34) = Max,
  grey (159,159,159) with white fill = locked; star = orange overlay on the icon; red badge (255,16,23) at the top right
  (about +44,-44 from the centre); level label text rows centre+67..+97; the timer / Complete bar (fill 61,61,61, green text)
  sits at centre+100..+130.
