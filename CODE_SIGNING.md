# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

## What is signed

Only files built from this repository by the [release workflow](.github/workflows/release.yml) on GitHub-hosted runners are signed:

- `MonitorFusion.exe`, the application
- `MonitorFusion-Setup-<version>.exe`, the installer that contains it

Third-party libraries are included unmodified. Every signing request is approved by hand before a release is published.

## Team

| Role | Members |
|------|---------|
| Committers and reviewers | [Repository collaborators](https://github.com/mathace/MonitorFusion/graphs/contributors) (changes from anyone else are reviewed by a committer before they are merged) |
| Approvers | [mathace](https://github.com/mathace) (repository owner) |

All team members use multi-factor authentication for GitHub and SignPath.

## Privacy

MonitorFusion sends nothing about you or your computer anywhere. It only connects to other systems in these cases:

| When | What it does | Can be turned off |
|------|--------------|-------------------|
| Update check (on by default) | Once a day, asks the GitHub API for the latest MonitorFusion release; an update is downloaded only when you choose to install it | Settings › Updates › Check for updates |
| You choose "Bing picture of the day" as a wallpaper | Downloads the picture from bing.com | Choose another wallpaper source |
| You set a wallpaper from a web address | Downloads the picture from the address you entered | Choose another wallpaper source |
| You turn on Remote control (off by default) | Answers requests from devices on your home network that know the PIN; nothing is reachable from the internet | Remote control › off |

Requests to GitHub and Bing are subject to the privacy policies of [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) and [Microsoft](https://privacy.microsoft.com/privacystatement).

## Uninstalling

Settings › Apps › MonitorFusion, or Start menu › MonitorFusion › Uninstall MonitorFusion. Settings are kept in `%APPDATA%\MonitorFusion` and can be deleted by hand.
