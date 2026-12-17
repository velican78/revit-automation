# TY_Extensions — Revit Slab Reinforcement Plugin

Open-source C# plugin for Autodesk Revit (2018–2027) designed to automate slab reinforcement detailing and structural drafting.

## Project Structure
- `src/` — Main solution (`RevitPlugin.sln`), multi-targeted for `net48` (Revit 2018–2024) and `net8.0-windows` (Revit 2025–2027).
- `installer/WebInstaller/` — Web installer that automatically downloads and configures the required .NET 8 Desktop Runtime.
- `src/RevitPlugin.App/TY_Extensions.addin` — Revit add-in manifest file (deployed to `%ProgramData%\Autodesk\Revit\Addins\<year>\`, with assemblies placed in the `TY_Extensions\` subfolder).

## Installation & Build
1. Open `src/RevitPlugin.sln` in Visual Studio 2022.
2. Select the target configuration corresponding to your Revit version (`net48` or `net8.0-windows`) and build the solution.
3. Copy `TY_Extensions.addin` and the compiled `TY_Extensions/` folder to `%ProgramData%\Autodesk\Revit\Addins\<year>\`, or run the web installer from `installer/WebInstaller/`.

## License
MIT License
