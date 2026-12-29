#!/usr/bin/env python3
"""Regenerate the checked-in Xcode project without external tools."""
from pathlib import Path
from hashlib import sha1
from json import dumps
import os
from icon_catalog import alternates
import xml.etree.ElementTree as ET

os.chdir(Path(__file__).resolve().parent.parent)
bundle = Path("NHShelf.xcodeproj")
scheme = bundle / "xcshareddata/xcschemes/NHShelf.xcscheme"
scheme.parent.mkdir(parents=True, exist_ok=True)
objects = {}
app, tests, ui = "NHShelf", "NHShelfTests", "NHShelfUITests"

def key(name):
    return sha1(("NHShelf.ios." + name).encode()).hexdigest()[:24].upper()

def put(identifier, isa, **fields):
    uid = key(identifier)
    assert uid not in objects, identifier
    objects[uid] = dict(isa=isa, **fields)
    return uid

def encode(obj, depth=0):
    indent = "\t" * depth
    if isinstance(obj, dict):
        return "{\n" + "".join(indent + "\t" + k + " = " + encode(v,depth+1) + ";\n" for k,v in obj.items()) + indent + "}"
    if isinstance(obj, list):
        return "(\n" + "".join(indent + "\t" + encode(v,depth+1) + ",\n" for v in obj) + indent + ")"
    if isinstance(obj, int) or obj in objects or obj in [key("project")]:
        return str(obj)
    return dumps(obj, ensure_ascii=False)

types = {".swift": "sourcecode.swift", ".png":"image.png", ".xcassets":"folder.assetcatalog",
         ".xcconfig":"text.xcconfig", ".plist":"text.plist.xml", ".xcprivacy":"text.xml"}
sources = {app:[],tests:[],ui:[]}
resources = []
def group(folder, target=None):
    children = []
    for path in sorted(Path(folder).iterdir()):
        if path.name.startswith(".") or path.name == "Local.xcconfig": continue
        if path.is_dir() and path.suffix != ".xcassets":
            children.append(group(path,target))
            continue
        if path.suffix not in types: continue
        ref = put(str(path), "PBXFileReference", path=path.name, lastKnownFileType=types[path.suffix], sourceTree="<group>")
        children.append(ref)
        if target:
            build = put("build-" + str(path), "PBXBuildFile", fileRef=ref)
            if path.suffix == ".swift": sources[target].append(build)
            else: resources.append(build)
    return put("group-" + str(folder),"PBXGroup", children=children, path=Path(folder).name, sourceTree="<group>")

groups = [group("NHShelf",app),group("Tests",tests),group("UITests",ui),group("Config")]
# Share the offline discovery fixtures with simulator tests, never with the app.
fixture = "Scripts/DiscoveryParity.swift"
groups.append(put(fixture, "PBXFileReference", path=fixture, lastKnownFileType=types[".swift"], sourceTree="<group>"))
sources[tests].append(put("build-" + fixture, "PBXBuildFile", fileRef=key(fixture)))
products = {}
for name in sources:
    ext = ".app" if name == app else ".xctest"
    products[name] = put("product-"+name, "PBXFileReference", explicitFileType="wrapper.application" if name == app else "wrapper.cfbundle",
                         includeInIndex=0, path=name+ext, sourceTree="BUILT_PRODUCTS_DIR")
productGroup = put("products", "PBXGroup", children=list(products.values()), name="Products", sourceTree="<group>")
root = put("root","PBXGroup", children=groups+[productGroup],sourceTree="<group>")

def configs(name):
    refs = []
    for variant in ["Debug", "Release"]:
        extra = {}
        if name == "project":
            extra["baseConfigurationReference"] = key("Config/Shared.xcconfig")
            settings = dict(ALWAYS_SEARCH_USER_PATHS="NO", SWIFT_EMIT_LOC_STRINGS="NO",
                            ENABLE_USER_SCRIPT_SANDBOXING="YES", GCC_C_LANGUAGE_STANDARD="gnu17",
                            CLANG_CXX_LANGUAGE_STANDARD="gnu++20", CLANG_WARN_DOCUMENTATION_COMMENTS="YES")
            if variant == "Debug":
                settings.update(SWIFT_OPTIMIZATION_LEVEL="-Onone", DEBUG_INFORMATION_FORMAT="dwarf",
                                ENABLE_TESTABILITY="YES", ONLY_ACTIVE_ARCH="YES",
                                SWIFT_ACTIVE_COMPILATION_CONDITIONS="$(inherited) DEBUG", GCC_OPTIMIZATION_LEVEL="0")
            else:
                settings.update(EXCLUDED_SOURCE_FILE_NAMES="Shelf.png Tide-*.png", SWIFT_OPTIMIZATION_LEVEL="-O", SWIFT_COMPILATION_MODE="wholemodule",
                                DEBUG_INFORMATION_FORMAT="dwarf-with-dsym",VALIDATE_PRODUCT="YES")
        else:
            suffix = {app:"",tests:".tests",ui:".uitests"}[name]
            settings = dict(PRODUCT_NAME="$(TARGET_NAME)", PRODUCT_BUNDLE_IDENTIFIER="$(NHSHELF_BUNDLE_ID)"+suffix,
                            LD_RUNPATH_SEARCH_PATHS=["$(inherited)", "@executable_path/Frameworks", "@loader_path/Frameworks"])
            if name == app:
                settings.update(INFOPLIST_FILE="Config/Info.plist", GENERATE_INFOPLIST_FILE="NO",
                                ASSETCATALOG_COMPILER_APPICON_NAME="AppIcon", ASSETCATALOG_COMPILER_GLOBAL_ACCENT_COLOR_NAME="AccentColor",
                                ASSETCATALOG_COMPILER_ALTERNATE_APPICON_NAMES=alternates,
                                ASSETCATALOG_COMPILER_OPTIMIZATION="space",
                                OTHER_LDFLAGS=["$(inherited)","-lz"], ENABLE_PREVIEWS="YES")
            else:
                settings.update(GENERATE_INFOPLIST_FILE="YES", SKIP_INSTALL="YES")
                if name == tests:
                    settings.update(BUNDLE_LOADER="$(TEST_HOST)", TEST_HOST="$(BUILT_PRODUCTS_DIR)/NHShelf.app/NHShelf")
                else:
                    settings["TEST_TARGET_NAME"] = app
        refs.append(put("config-"+name+variant, "XCBuildConfiguration", name=variant, buildSettings=settings, **extra))
    return put("configs-"+name,"XCConfigurationList",buildConfigurations=refs, defaultConfigurationIsVisible=0, defaultConfigurationName="Release")

targets = []
attrs = {}
for name, files in sources.items():
    phases = []
    for kind, refs in [("Sources", files), ("Frameworks",[]), ("Resources",resources if name == app else [])]:
        phases.append(put(name + kind, "PBX"+kind+"BuildPhase", buildActionMask=2147483647, files=refs,
                          runOnlyForDeploymentPostprocessing=0))
    deps = []
    attributes = {"CreatedOnToolsVersion":"27.0"}
    if name != app:
        proxy = put("proxy-"+name, "PBXContainerItemProxy", containerPortal=key("project"), proxyType=1,
                    remoteGlobalIDString=key(app), remoteInfo=app)
        deps.append(put("dep-"+name, "PBXTargetDependency", target=key(app), targetProxy=proxy))
        attributes["TestTargetID"] = key(app)
    product_type = {app:"application",tests:"bundle.unit-test",ui:"bundle.ui-testing"}[name]
    targets.append(put(name, "PBXNativeTarget", buildConfigurationList=configs(name), buildPhases=phases, buildRules=[],
                       dependencies=deps, name=name, productName=name, productReference=products[name],
                       productType="com.apple.product-type."+product_type))
    attrs[key(name)] = attributes

project = put("project","PBXProject", attributes=dict(BuildIndependentTargetsInParallel="YES",LastSwiftUpdateCheck="2700",
              LastUpgradeCheck="2700",TargetAttributes=attrs), buildConfigurationList=configs("project"),
              compatibilityVersion="Xcode 14.0", developmentRegion="zh-Hans", hasScannedForEncodings=0,
              knownRegions=["zh-Hans","en","Base"], mainGroup=root, productRefGroup=productGroup,
              projectDirPath="", projectRoot="", targets=targets)
contents = dict(archiveVersion=1,classes={},objectVersion=56,objects=objects,rootObject=project)
(bundle/"project.pbxproj").write_text("// !$*UTF8*$!\n" + encode(contents) + "\n")

xml = ET.Element("Scheme",LastUpgradeVersion="2700", version="1.7")
def buildable(parent,name):
    ET.SubElement(parent,"BuildableReference",BuildableIdentifier="primary",BlueprintIdentifier=key(name),
                  BuildableName=name+(".app" if name==app else ".xctest"),BlueprintName=name,
                  ReferencedContainer="container:NHShelf.xcodeproj")
build = ET.SubElement(xml,"BuildAction",parallelizeBuildables="YES",buildImplicitDependencies="YES")
entries = ET.SubElement(build,"BuildActionEntries")
for name in sources:
    yes = "YES" if name == app else "NO"
    buildable(ET.SubElement(entries,"BuildActionEntry",buildForTesting="YES",buildForRunning=yes,
            buildForProfiling=yes,buildForArchiving=yes,buildForAnalyzing=yes),name)
debug = dict(buildConfiguration="Debug",selectedDebuggerIdentifier="Xcode.DebuggerFoundation.Debugger.LLDB",
             selectedLauncherIdentifier="Xcode.DebuggerFoundation.Launcher.LLDB")
test = ET.SubElement(xml, "TestAction",**debug,shouldUseLaunchSchemeArgsEnv="NO")
items = ET.SubElement(test, "Testables")
for name in [tests,ui]:
    buildable(ET.SubElement(items, "TestableReference",skipped="NO",parallelizable="NO"),name)
buildable(ET.SubElement(test,"MacroExpansion"),app)
arguments = ET.SubElement(test,"CommandLineArguments")
ET.SubElement(arguments, "CommandLineArgument", argument="-NHShelfUITests", isEnabled="YES")
run = ET.SubElement(xml,"LaunchAction",**debug,launchStyle="0",useCustomWorkingDirectory="NO",ignoresPersistentStateOnLaunch="NO",
                    debugDocumentVersioning="YES",debugServiceExtension="internal",allowLocationSimulation="YES")
buildable(ET.SubElement(run,"BuildableProductRunnable",runnableDebuggingMode="0"),app)
profile = ET.SubElement(xml,"ProfileAction",buildConfiguration="Release",shouldUseLaunchSchemeArgsEnv="YES",
                        savedToolIdentifier="",useCustomWorkingDirectory="NO",debugDocumentVersioning="YES")
buildable(ET.SubElement(profile,"BuildableProductRunnable",runnableDebuggingMode="0"),app)
ET.SubElement(xml, "AnalyzeAction",buildConfiguration="Debug")
ET.SubElement(xml, "ArchiveAction",buildConfiguration="Release",revealArchiveInOrganizer="YES")
ET.indent(xml)
ET.ElementTree(xml).write(scheme,encoding="utf-8",xml_declaration=True)
print("NHShelf.xcodeproj",len(sources[app]),"app files,",len(resources),"resources")
