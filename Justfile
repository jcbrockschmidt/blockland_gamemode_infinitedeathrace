set windows-shell := ["powershell.exe", "-NoProfile", "-Command"]

zip_name := "Gamemode_Infinite_Death_Race.zip"

# Allowlist of what the game needs. Add each new top-level file here.
files := (
    "server.cs " +
    "description.txt " +
    "namecheck.txt " +
    "gamemode.txt " +
    "colorSet.txt " +
    "save.bls " +
    "spawn_room.bls " +
    "slayer.mgame.csv " +
    "preview.jpg " +
    "thumb.jpg " +
    "scripts " +
    "shapes"
)

# Build the add-on zip into the folder "dest".
build dest=justfile_directory():
    & "$env:SystemRoot\System32\tar.exe" -a -cf '{{ join(invocation_directory_native(), dest, zip_name) }}' {{ files }}
