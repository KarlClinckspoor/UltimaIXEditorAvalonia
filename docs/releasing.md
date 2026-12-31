# Making a release

1. Raise `<Version>` in `Directory.Build.props` and write `docs/release-notes/VERSION.md`.
2. Run all tests, also with `U9_GAMEDATA` naming a game folder that has the unofficial `u9.exe` 1.19f, and `U9_SAVES` a folder with saved games.
3. Make the packages, in a folder outside the repository:

   ```
   python3 tools/make_release.py ../u9-editor-release
   ```

   It publishes the editor, the mod manager and both command line tools for Windows x64 and Linux x64 with .NET inside, adds the licences,
   and stops if a package holds a game file, a part of the clang build or a path of this computer. Beside the packages it writes `SHA256SUMS`.
   It uploads nothing.
4. Unpack each package in a new folder and start it with fresh settings (`XDG_CONFIG_HOME` on Linux, a new Wine prefix for Windows): find a
   game, make a copy, open a map, save a change, open the mod manager.
   `U9_PACKAGE=FOLDER python3 .claude/skills/check-u9editor/checks.py run` does the window checks with the programs of an unpacked Linux package.
5. Tag `vVERSION` and publish both packages and `SHA256SUMS` with the notes. The packages are not signed.

No package of the clang build and no patch of it goes into a release: the editor downloads them from their own page.
