# Mount projects

One folder per mount, copied from `templates/mount-template/`. Build on Dylan's PC:

```
dotnet build mounts/<Name> -p:SboxDir="D:\SteamLibrary\steamapps\common\sbox"
```

The build copies the DLL to `<sbox>\mounts\<MountFolderName>\`. Close s&box first. Rename every template placeholder (see `mount-new-game` step 2), especially `MountFolderName` and the `Ident` AssemblyMetadata, or the mount collides with others or is silently skipped.
