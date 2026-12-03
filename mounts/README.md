# Mount projects

One folder per mount, copied from `templates/mount-template/`. Build on Dylan's PC:

```
dotnet build mounts/<Name> -p:SboxDir="D:\SteamLibrary\steamapps\common\sbox"
```

The build copies `package.local.<ident>.dll` to `<sbox>\mounts\<Name>\`. Close s&box first.
