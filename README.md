## RimWorld 1.7

This branch supports RimWorld 1.7 only. Install the mod with About, Assemblies,
Atmospheres, AssetBundles, Compat, Defs, Languages, Native, Patches, Textures and
LoadFolders.xml at the mod root. Use a clean destination when upgrading from
the versioned layout. Keep the previous package separately if you play on 1.6.

The local solver runs managed code. Global climate uses the platform libraries
in Native/WebGpu. LoadFolders.xml selects compatibility packages at startup.

### Building

Use the .NET SDK with the .NET 8 targeting pack and .NET 10 reference assemblies.
Set RimWorld17Dir to the directory containing RimWorld.dll and Net10RefDir to
the .NET 10 reference directory. Include a trailing slash on both paths.

```powershell
dotnet build Source/AtmosphereOverhaul/AtmosphereOverhaul.csproj -c Release `
  "-p:RimWorld17Dir=C:/Games/RimWorld/" `
  "-p:Net10RefDir=C:/Program Files/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.15/ref/net10.0/"
```

Replace the example paths with your installed versions. The main project builds
GlobalEngine and writes both DLLs to Assemblies. Build individual compatibility
projects under Source/Compat or build Source/AtmosphereOverhaul.sln with the
same properties for all five projects. The full solution needs Dubs Bad Hygiene,
Dubs Central Heating, Vanilla Expanded Framework and Vanilla Gravship Expanded.
Override DbhAssemblies, DchAssemblies, VefAssemblies and VgeAssemblies for
nonstandard Workshop locations. Each compatibility project writes to its own
Compat/<mod>/Assemblies directory.

# Atmpsphere Overhaul

I really want to write something about my development experience over the half year, but currently i dont have that much time. 

but on the other hand, AO's approach is definitely not a best engineering practice by far, especially the choice of webgpu(that is because i am more familiar with wgsl). So, some further update with the help of AI is definitely on my plan. I lost all my ego seeing AI could write flawless shaders and engines by september, while in May they still struggled writing good multithread computation without blocking everything pointlessly with thread locks. 
Yeah, what a time to be alive. 
