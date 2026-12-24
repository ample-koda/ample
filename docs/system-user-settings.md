# System-user settings

Choices of the user of this computer: defaults your projects take over, and choices for one project that must not travel with that project. AMPLE keeps them in
`settings.json` in the AMPLE folder of the user (`%LOCALAPPDATA%\ample` on Windows, `~/.local/share/ample` on Linux, or the folder in `AMPLE_HOME`), the file that also
holds `packsFolder`. Nothing of it is written into a project, an export or a backup of a project.

```json
{
  "packsFolder": "D:\\packs",
  "defaults": { "assistant.codexOwnTools": "off" },
  "projects": { "D:\\songs\\one": { "assistant.codexOwnTools": "on" } }
}
```

## Which value counts

The first of these that says something:

1. your choice for this project on this computer (`projects`, by the full path of the project folder);
2. what the project's own file says, only for a setting that a project may choose;
3. your default for all projects (`defaults`);
4. the value AMPLE starts with.

A project folder that you move or copy starts with your default again. A setting that is not in the file says nothing, so the next step counts. A setting that is there with a value
it does not take (another word, a number, a list, or `null`) gives the value of step 4, whatever your default is, and so does a file that cannot be read: a typing error never opens
something. AMPLE does not write over a file it cannot read: it says so, and you repair or remove the file.

## The settings

| Name | Values | Starts as | May a project choose it? | Where in Serendipity |
|---|---|---|---|---|
| `assistant.codexOwnTools` | `off`, `on` | `off` | no: it gives access to your computer | *Settings > Defaults for my projects*, and *Project settings > Tools of my own Codex* |
| `sourceControl.checkpointOnSaveAll` | `off`, `on` | `on` | no | *Project settings > Source control* |
| `sourceControl.newProjects` (only a default) | `off`, or the name of a source control system | `off` | no | the wizard *Turn on source control*, and *Project settings > Source control* |
| `sourceControl.confirmed` (only per project) | `off`, or the name of a source control system | `off` | no | kept when you turn source control on |

What it does is in [AI assistant](ai-assistant.md#own-tools-and-more-than-one-task). The web server does not read this setting: there the administrator decides in the
policy file.

The three of source control are in [History management](history-management.md). One is stricter than the rule above: when the file cannot be read, *Save all* makes no checkpoint.

## Adding a setting

Add one `SystemUserSetting` to `SystemUserSettings.All` (`src/Ample.Audio/IO/SystemUserSettings.cs`) and ask `SystemUserSettings.Resolve` for the value where it is used, so
the order above lives in one place. A setting that gives access to the computer starts closed and has `ProjectMayChoose: false`. The Studio, the server and the command line
can all change the file; every change goes through `AmpleHome.ChangeSettingsFile`, which does one at a time and keeps the names it does not know.
