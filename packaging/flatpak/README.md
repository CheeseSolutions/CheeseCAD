# Flatpak

Not yet built end to end (needs `flatpak-builder` and network for the first build).

1. Generate the offline NuGet sources (re-run when packages change):

   ```sh
   curl -LO https://raw.githubusercontent.com/flatpak/flatpak-builder-tools/master/dotnet/flatpak-dotnet-generator.py
   python3 flatpak-dotnet-generator.py --dotnet 10 --freedesktop 25.08 --runtime linux-x64 \
       --destdir nuget-sources packaging/flatpak/nuget-sources.json src/CheeseCAD.App/CheeseCAD.App.csproj
   ```

   (and once more for `src/CheeseCAD.Cli/CheeseCAD.Cli.csproj`, merging the two JSON arrays).

2. Fill in the Boost tarball checksum in `io.github.CheeseSolutions.CheeseCAD.yml`.

3. Build and install for the current user:

   ```sh
   sudo dnf install flatpak-builder
   flatpak install --user flathub org.freedesktop.Sdk//25.08 org.freedesktop.Sdk.Extension.dotnet10//25.08
   flatpak-builder --user --install --force-clean build-flatpak packaging/flatpak/io.github.CheeseSolutions.CheeseCAD.yml
   flatpak run io.github.CheeseSolutions.CheeseCAD
   ```

The AppImage (`packaging/appimage/build-appimage.sh`) is the tested route for now.
