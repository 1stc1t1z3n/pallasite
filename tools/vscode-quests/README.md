# Quests in Visual Studio Code

Colours, brackets and comments for `*.quest`, and the faults of `--check-quests` as red lines and entries of the Problems list. There is no program in it: only these files.

1. In VS Code press `Ctrl+Shift+P`, choose **Developer: Install Extension from Location...** and pick this folder.
2. Open the folder of your server, the one with `Pallasite.Single` and `data`.
3. Copy `tasks.json` from here to a folder `.vscode` in it. Where the game server is a program of its own, write `Pallasite.Game` in it.
4. `Ctrl+Shift+B` checks the quests. Do it again after a change: the red lines are of the last check.

The task needs a server newer than 0.2.0, the first that reads `.quest` files: `Pallasite.Single` 0.2.0 does not have `--check-quests`, so the task ends with nothing checked. `Pallasite.Single --version` says which one you have. The colours need no server.

How to write a quest: [writing-quests.md](../../docs/guide/guides/writing-quests.md).
