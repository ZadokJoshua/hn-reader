# HN Reader privacy policy

_Last updated: 2 December 2026_

HN Reader is an unofficial Hacker News client for Windows, made by Zadok Joshua. This policy
explains what the app does with your information. In short: it has no accounts, no analytics,
no ads and no tracking, and everything it stores stays on your PC.

## What the app collects

Nothing. HN Reader does not collect, sell or share personal information, and the developer
receives no data from the app.

## What the app connects to

To show you Hacker News, the app makes ordinary web requests to these services. Like any
website you visit, they can see your IP address and the request itself.

| Service | Why |
|---|---|
| `hacker-news.firebaseio.com` (the official Hacker News API) | Story lists and story details |
| `news.ycombinator.com` | Comment threads and comment counts |
| `www.google.com/s2/favicons` and `icons.duckduckgo.com` | Small site icons shown next to stories. Only the story's website domain (for example `github.com`) is sent |
| The story's own website | Its icon (`/favicon.ico`), when the services above don't have one |

These services have their own privacy policies. HN Reader sends them no identifiers, cookies
or account details of its own.

When you open a story or a link, it opens in your default web browser, and that website's
own privacy policy applies.

## What the app stores on your PC

- **Settings**: your theme, and whether to confirm before opening links in comments.
- **Favourites** you save.
- **Cached site icons**, stored as small images, refreshed after 30 days at most and never
  more than 10 MB in total.
- **Error logs**: warnings and errors only, which may mention a story ID or website domain.
  They never leave your PC, and files older than 7 days are deleted automatically.

All of this lives in your Windows user profile, in the app's own data folder. Uninstalling
the app removes it. If you export your favourites, the exported file goes wherever you choose
to save it.

## Children

The app does not knowingly collect information from anyone, including children. It shows
public content from Hacker News, which is written by its users.

## Changes

If this policy changes, the new version will be published at the same address with a new
"Last updated" date.

## Contact

Questions about this policy: open an issue at
[github.com/ZadokJoshua/hn-reader/issues](https://github.com/ZadokJoshua/hn-reader/issues).
