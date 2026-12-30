# Theme extensions

Theme token overrides belong in this folder, one file per theme under `:root[data-theme="..."]`, linked from index.html after the other stylesheets.
`web/app/theme-boot.js` knows the themes; add a theme there and in `web/lib/test/theme-contrast.test.mjs`. Keep text and surface contrast at or above 4.5:1.

- `metal.css`, `neon.css`, `dark.css`: the colours of the three themes of Serendipity.
- `native.css`: what the three share, under `:root[data-native]` (shapes, materials, density). A theme differs there only by its tokens.
