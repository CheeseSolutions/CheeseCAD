# Flatpak

Not yet built end to end (needs `flatpak-builder` and network for the first build).

1. Generate the offline NuGet sources (re-run when packages change):

   ```sh
   curl -LO https://raw.githubusercontent.com/flatpak/flatpak-builder-tools/master/dotnet/flatpak-dotnet-generator.py
   python3 flatpak-dotnet-generator.py --dotnet 11 --freedesktop 26.08 --runtime linux-x64 \
       --destdir nuget-sources packaging/flatpak/nuget-sources.json src/CheeseCAD.App/CheeseCAD.App.csproj
   ```

   (and once more for `src/CheeseCAD.Cli/CheeseCAD.Cli.csproj`, merging the two JSON arrays).

   The generator only sees package references. `CheeseSolutions.Sdk` (the MSBuild SDK pinned in `global.json`) also has
   to be in the offline sources, and the build has to find it there through a `nuget.config`. Untested: check it on the
   first end-to-end build.

2. Fill in the Boost tarball checksum in `io.github.CheeseSolutions.CheeseCAD.yml`.

3. Build and install for the current user:

   ```sh
   sudo dnf install flatpak-builder
   flatpak install --user flathub org.freedesktop.Sdk//26.08 org.freedesktop.Sdk.Extension.dotnet11//26.08
   flatpak-builder --user --install --force-clean build-flatpak packaging/flatpak/io.github.CheeseSolutions.CheeseCAD.yml
   flatpak run io.github.CheeseSolutions.CheeseCAD
   ```

The AppImage (`packaging/appimage/build-appimage.sh`) is the tested route for now.
