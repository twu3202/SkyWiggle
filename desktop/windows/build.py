"""Compile the desktop app and practice window without running either program."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
SRC = ROOT / "src"
PRACTICE = ROOT / "practice"
# Preserve the build order of partial classes.
SOURCES = """
    Acoustics EndpointWeights Keyword FastSpeech Microphone Core
    LiveRun Voice Pipeline Weights Ground FindField
    Plan Gpu StopIntent Prosody SpeechTail NegModel
    Evidence Online Lexicon Quiet Concurrent Endpoint
    SpeechContinuation ActionDecision PadLease Transaction AcousticEndpoint SemanticEndpoint
    TurnProsody Recheck Capture LiveVideo Clauses DesktopActions
    PlannerUI LocalDictation AuthorizedUI ExternalWrite PadUI BlankPad
    DraftUI InferenceScheduling App LaunchIntent AppCatalog CommandBar Lifetime
    FolderIntent FolderNavigation DraftGuard EngineMessages EnglishCommand VerifyUI PlannerChecks
    AssemblyInfo
""".split()


def managed(packages, out, dotnet, *, tests=False, wgc=False):
    versions = ET.parse(ROOT / "packages.config").getroot()
    dirs = {p.get("id").lower(): p.get("id") for p in versions}

    def package(name):
        folder = packages / dirs[name]
        if not folder.is_dir():
            folder = packages / name
        if not folder.is_dir():
            raise FileNotFoundError(f"Restore {dirs[name]} from packages.config first")
        return folder

    compiler = package("microsoft.net.compilers.toolset") / "tasks/netcore/bincore/csc.dll"
    fx = package("microsoft.netframework.referenceassemblies.net48") / "build/.NETFramework/v4.8"
    win = package("microsoft.windows.sdk.contracts") / "ref/netstandard2.0"
    runtime = package("system.runtime.windowsruntime") / "ref/netstandard2.0/System.Runtime.WindowsRuntime.dll"
    refs = [fx / (name + ".dll") for name in (
        "mscorlib", "System", "System.Core", "Microsoft.CSharp", "System.Speech",
        "System.Xml", "System.Drawing", "System.Xaml", "System.Windows.Forms",
        "PresentationFramework", "PresentationCore", "WindowsBase", "System.Web.Extensions",
        "Facades/System.Runtime", "Facades/System.Runtime.InteropServices.WindowsRuntime",
        "Facades/netstandard",
    )]
    refs.extend([runtime, win / "Windows.WinMD", win / "Windows.Foundation.FoundationContract.winmd",
                 win / "Windows.Foundation.UniversalApiContract.winmd"])
    for path in [compiler, *refs]:
        if not path.is_file():
            raise FileNotFoundError(path)
    options = [
        dotnet, compiler, "-nologo", "-noconfig", "-nostdlib+", "-deterministic+",
        "-debug-", "-optimize+", "-utf8output", "-codepage:65001", "-target:winexe",
        "-platform:x64", "-langversion:5", f"-win32icon:{SRC / 'SkyWiggle.ico'}",
        *[f"-r:{path}" for path in refs],
    ]
    sources = [SRC / (name + ".cs") for name in SOURCES if wgc or name != "Capture"]
    if wgc:
        options.append("-define:OPTIONAL_WGC")
    xaml = SRC / "Live.xaml"
    if ET.parse(xaml).getroot().get("Title") != "SkyWiggle Desktop":
        raise ValueError("Unexpected desktop window title")
    subprocess.run([*options, "-main:Wiggle.App", f"-out:{out / 'SkyWiggle.exe'}",
                    f"-win32manifest:{SRC / 'Live.manifest'}", f"-resource:{xaml},Live.xaml",
                    *sources], check=True)
    if tests:
        console = [opt if opt != "-target:winexe" else "-target:exe" for opt in options]
        for name in ("SnapshotSafetyTests", "PacedPolicyTests", "SeparateTurnsTests", "ReceiptTests", "InferenceSchedulingTests"):
            subprocess.run([*console, f"-main:Wiggle.{name}", f"-out:{out / (name + '.exe')}",
                            *sources, ROOT / "tests" / (name + ".cs")], check=True)
    subprocess.run([*options, "-main:Wiggle.Practice", f"-out:{out / 'Practice.exe'}",
                    f"-win32manifest:{PRACTICE / 'Practice.manifest'}", PRACTICE / "Practice.cs"],
                   check=True)
    shutil.copyfile(SRC / "App.config", out / "SkyWiggle.exe.config")
    shutil.copyfile(SRC / "SkyWiggle.ico", out / "SkyWiggle.ico")


def native(out, *, tests=False, wgc=False):
    if os.name != "nt":
        raise SystemExit("Use an x64 MSVC developer prompt to compile the native libraries")
    shared = ROOT.parents[1] / "native"
    src = ROOT / "native"
    subprocess.run([sys.executable, "-B", shared / "pack.py", out, "--half-embedding"], check=True)
    common = ["cl", "/nologo", "/O2", "/MT", "/EHsc", "/utf-8"]
    options = [*common, "/std:c++17", "/fp:fast", "/arch:AVX2", "/D__FMA__=1",
               "/I.", f"/I{shared}"]
    link = ["/link", "/INCREMENTAL:NO", "/Brepro"]
    subprocess.run([*options, "/c", src / "Regions.cpp", src / "Resize.cpp"], cwd=out, check=True)
    exports = ["sw_step", "sw_snapshot", "sw_retarget", "sw_prepare_recent", "sw_digit_supported", "sw_create", "sw_destroy", "sw_regions", "sw_resize"]
    subprocess.run([*options, "/DSW_DESKTOP_DEPTH=Adaptive", src / "sky.cpp", "Regions.obj", "Resize.obj", "/LD",
                    "/Fe:SkyVision.dll", *link, *["/EXPORT:" + name for name in exports]],
                   cwd=out, check=True)
    if tests:
        defines = [options[0], f"/I{src}", *options[1:], "/DSW_DESKTOP_DEPTH=Adaptive"]
        subprocess.run([*defines, "/DSW_VERIFY_DENSE=1", src / "sky.cpp", "/LD",
                        "/Fe:original.dll", *link, *["/EXPORT:" + name for name in exports[:-2]]],
                       cwd=out, check=True)
        for name in ("snapshot", "sparse", "patch"):
            libs = ["SkyVision.lib"] if name == "snapshot" else []
            subprocess.run([*defines, shared / f"desktop_{name}_test.cpp", *libs,
                            f"/Fe:{name}.exe", *link], cwd=out, check=True)
        subprocess.run([*defines, ROOT / "tests" / "VisualKernelsTests.cpp",
                        "/Fe:VisualKernelsTests.exe", *link], cwd=out, check=True)
    if not wgc:
        return
    subprocess.run([*common, "/std:c++20", "/permissive-", "/Zc:__cplusplus", "/bigobj",
                    "/D_WIN32_WINNT=0x0A00", "/LD", src / "Capture.cpp", "/Fe:SkyCapture.dll",
                    *link, "windowsapp.lib", "d3d11.lib", "dwmapi.lib", "user32.lib"],
                   cwd=out, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--packages", type=Path, default=ROOT / "build/packages")
    parser.add_argument("--out", type=Path, default=ROOT / "build/bin")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--managed-only", action="store_true")
    parser.add_argument("--tests", action="store_true", help="also compile offline fixtures")
    parser.add_argument("--with-wgc", action="store_true", help="build optional Direct3D window capture")
    args = parser.parse_args()
    output = args.out.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if not args.with_wgc and (output / "SkyCapture.dll").exists():
        parser.error("Choose a clean --out directory without optional capture components")
    managed(args.packages.resolve(), output, args.dotnet, tests=args.tests, wgc=args.with_wgc)
    if not args.managed_only:
        native(output, tests=args.tests, wgc=args.with_wgc)
    print(f"Compiled to {output}")
