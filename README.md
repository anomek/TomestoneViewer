# ![TomestoneViewer](images/icon.png) TomestoneViewer

Check prog points in savage and ultimate raids for your party or any player, straight from [Tomestone.gg](https://tomestone.gg).

## Installation

See: https://github.com/anomek/MyDalamudPlugins

## Features

### FFLogs

See when a player last cleared an encounter and how many times, on their current role and in total.  
Needs to be set up in `/ts config` before use.

### PlayerTrack

If the [PlayerTrack](https://github.com/Infiziert90/PlayerTrack) plugin is installed, your notes about a player are shown next to their name.

### PF Radar

Check who's in a party finder listing and their prog point before you join.  
Can be enabled in `/ts config`.

#### How does it work

A party finder listing already tells the game everyone's ID, but not who they are. The plugin works that out.

First, it checks players you've come across before, remembered on your computer.

For anyone it doesn't recognise, it opens their adventurer plate in the background to learn their name. To the server this is the same request as opening a plate yourself from the menu, and it's the only extra request the plugin sends.

It does mean several plates of players who aren't anywhere near you can be opened within a few seconds, which isn't something a player would normally do. The chance of this causing any trouble for your account is very low, but it's worth knowing before you enable it.

### Streamer mode

Enable it in `/ts config` to stop the plugin from changing the game's native UI, so it isn't visible on stream that the plugin is running:

* no "View on Tomestone" entry in context menus
* PF Radar leaves the game's party finder window untouched, member names are shown only in the plugin's own window

## Usage

| Command | |
|---|---|
| `/ts` | Toggle the main window |
| `/ts party` or `/ts p` | Open the party view |
| `/ts <name>` | Search for a character, placeholders like `<t>`, `<1>` or `<mo>` work too |
| `/tsconfig` or `/ts config` | Toggle the configuration window |

You can also right-click a player in game and pick "View on Tomestone".

## Screenshots

![Party view](images/party.png)
![PF Radar](images/pf_radar.png)
![Configuration](images/config.png)

## Acknowledgements

* Plugin based on [Aireil's FFLogsViewer](https://github.com/Aireil/FFLogsViewer)
