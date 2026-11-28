# Infinite Deathrace

A [Blockland](https://www.blockland.us/) gamemode where players race and fight on an infinitely generating track.

## Building

### Setup

Install [just](https://github.com/casey/just) with winget:

```
winget install --id Casey.Just --exact
```

For other install methods, see the
[just installation instructions](https://github.com/casey/just#installation).

### Build the add-on

From the root of this repository, run:

```
just build
```

This creates `Gamemode_InfiniteDeathrace.zip` in the same folder. To put the zip
somewhere else, give the path of an existing folder:

```
just build "C:\path\to\folder"
```

If you add a new top-level file that the game needs, add it to the list in the
`Justfile`. New `.cs` files in `scripts/` are included automatically.
