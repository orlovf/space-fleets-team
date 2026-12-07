"""Run each VSTest project and enforce coverage from raw Coverlet points."""

import argparse
import filecmp
import json
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

SOLUTION = Path("SpaceFleets.slnx")
SETTINGS = Path(".github/coverage.runsettings")
SOURCE_SUFFIXES = {".cs", ".fs", ".vb"}
BUILD_PROPERTIES = ["-p:Configuration=Release", "-p:ContinuousIntegrationBuild=true"]


def repository_files():
    output = subprocess.check_output(
        ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"]
    )
    return {Path(path) for path in output.decode().split("\0") if path}


def is_project(path):
    return path.suffix.lower().endswith("proj")


def detect_project(files):
    if SOLUTION in files:
        return True
    if any(
        is_project(path) or path.suffix.lower() in SOURCE_SUFFIXES | {".sln", ".slnx", ".csx"}
        for path in files
    ):
        raise ValueError(f".NET sources or projects exist without {SOLUTION}")
    return False


def project_inventory(files):
    projects = {
        Path(node.attrib["Path"].replace("\\", "/"))
        for node in ET.parse(SOLUTION).findall(".//Project")
    }
    missing = {path for path in files if is_project(path)} - projects
    if missing:
        raise ValueError(f"Projects outside {SOLUTION}: {', '.join(map(str, sorted(missing)))}")

    production, tests, compiled, names = {}, {}, set(), set()
    for project in sorted(projects):
        data = json.loads(subprocess.check_output([
            "dotnet", "msbuild", str(project), "-nologo", *BUILD_PROPERTIES,
            "-getProperty:AssemblyName,IsTestProject,TargetPath,TargetFrameworks",
            "-getItem:Compile",
        ]))
        properties = data["Properties"]
        name = properties["AssemblyName"]
        if not re.fullmatch(r"[A-Za-z0-9_.-]+", name) or name.casefold() in names:
            raise ValueError(f"{project}: invalid or duplicate AssemblyName {name!r}")
        names.add(name.casefold())
        if properties["TargetFrameworks"]:
            raise ValueError(f"{project}: coverage requires a single target framework")

        target = Path(properties["TargetPath"])
        if target.suffix != ".dll" or not target.is_file():
            raise ValueError(f"{project}: Release assembly missing: {target}")
        compiled.update(Path(item["FullPath"]) for item in data["Items"]["Compile"])
        if properties["IsTestProject"].lower() == "true":
            tests[project] = target
        else:
            production[name] = target

    loose_sources = {
        path for path in files if path.suffix.lower() in SOURCE_SUFFIXES
        and path.resolve() not in compiled
    }
    if loose_sources:
        raise ValueError(f"Sources outside Compile: {', '.join(map(str, sorted(loose_sources)))}")
    if not production or not tests:
        raise ValueError("Both production assemblies and VSTest projects are required")
    return production, tests


def read_coverage(report):
    root = ET.parse(report).getroot()
    if root.tag != "CoverageSession":
        raise ValueError(f"{report}: expected an OpenCover report")

    modules = {}
    for module in root.findall("./Modules/Module"):
        name = module.findtext("ModuleName")
        if not name or name in modules:
            raise ValueError(f"{report}: missing or duplicate OpenCover module name")
        files = {file.attrib["uid"]: file.attrib["fullPath"] for file in module.findall("./Files/File")}
        points = {}
        modules[name] = points
        for method in module.findall("./Classes/Class/Methods/Method"):
            signature = method.findtext("Name")
            if not signature:
                raise ValueError(f"{report}: method without a signature in {name}")
            for kind, xpath in (
                ("sequence", "./SequencePoints/SequencePoint"),
                ("branch", "./BranchPoints/BranchPoint"),
            ):
                for point in method.findall(xpath):
                    source = files[point.attrib["fileid"]]
                    line, hits = int(point.attrib["sl"]), int(point.attrib["vc"])
                    if not source or line <= 0 or hits < 0:
                        raise ValueError(f"{report}: invalid coverage point in {name}")
                    location = (kind, source, line, signature)
                    if kind == "sequence":
                        start_column, end_line, end_column = (
                            int(point.attrib[key]) for key in ("sc", "el", "ec")
                        )
                        if (end_line, end_column) < (line, start_column):
                            raise ValueError(f"{report}: invalid sequence point span in {name}")
                        # Coverlet's OpenCover emitter supplies ordinal and span,
                        # but can omit the sequence point's IL offset.
                        offset = point.get("offset")
                        position = ("offset", int(offset)) if offset is not None else (
                            "ordinal", int(point.attrib["ordinal"])
                        )
                        location += (start_column, end_line, end_column, position)
                    else:
                        location += tuple(int(point.attrib[key]) for key in ("offset", "path", "ordinal"))
                    if location in points:
                        raise ValueError(f"{report}: duplicate coverage point in {name}: {location}")
                    points[location] = hits > 0
        if not any(point[0] == "sequence" for point in points):
            raise ValueError(f"{report}: {name} has no coverable lines")
    if not modules:
        raise ValueError(f"{report}: no production modules reported")
    summary = root.find("Summary")
    if summary is None:
        raise ValueError(f"{report}: missing OpenCover summary")
    for kind, field in (("sequence", "SequencePoints"), ("branch", "BranchPoints")):
        hits = [hit for points in modules.values() for point, hit in points.items() if point[0] == kind]
        if (len(hits), sum(hits)) != (int(summary.attrib[f"num{field}"]), int(summary.attrib[f"visited{field}"])):
            raise ValueError(f"{report}: {kind} points disagree with the OpenCover summary")
    return modules


def merge_coverage(merged, modules, report):
    for name, points in modules.items():
        if name not in merged:
            merged[name] = points.copy()
            continue
        previous = merged[name]
        if previous.keys() != points.keys():
            raise ValueError(f"{report}: inconsistent instrumented points for {name}")
        for point, covered in points.items():
            previous[point] |= covered


def require_full_coverage(expected, merged):
    missing = expected - merged.keys()
    unexpected = merged.keys() - expected
    if missing or unexpected:
        raise ValueError(f"Coverage modules missing: {sorted(missing)}; unexpected: {sorted(unexpected)}")

    failures = []
    for name, points in sorted(merged.items()):
        lines, branches = {}, []
        for (kind, source, start_line, _, *details), hit in points.items():
            if kind == "branch":
                branches.append(hit)
                continue
            _, end_line, _, _ = details
            # A line is fully covered only after every point spanning it was hit.
            for line in range(start_line, end_line + 1):
                key = (source, line)
                lines[key] = lines.get(key, True) and hit
        for kind, covered in (("line", lines.values()), ("branch", branches)):
            print(f"{name}: {kind} coverage {sum(covered)}/{len(covered)}", flush=True)
            if not all(covered):
                failures.append(f"{name} ({kind})")
    if failures:
        raise ValueError(f"Coverage below 100%: {', '.join(failures)}")


def run_coverage(results):
    production, tests = project_inventory(repository_files())
    results.mkdir(parents=True)
    settings_path = results / "coverage.runsettings"
    settings = ET.parse(SETTINGS)
    config = settings.find("./DataCollectionRunSettings/DataCollectors/DataCollector/Configuration")
    ET.SubElement(config, "Include").text = ",".join(f"[{name}]*" for name in sorted(production))
    settings.write(settings_path, encoding="utf-8", xml_declaration=True)

    merged = {}
    for index, (project, target) in enumerate(tests.items(), start=1):
        output = results / f"test-{index}"
        subprocess.run([
            "dotnet", "test", str(project), *BUILD_PROPERTIES, "--no-build",
            "--collect:XPlat Code Coverage", "--settings", str(settings_path),
            "--results-directory", str(output), "--logger", "trx;LogFileName=tests.trx",
        ], check=True)

        counters = ET.parse(output / "tests.trx").find("./{*}ResultSummary/{*}Counters")
        if counters is None or int(counters.attrib["executed"]) <= 0:
            raise ValueError(f"{project}: no tests executed")
        # VSTest writes the collector attachment one level down. The TRX
        # logger can also copy it into its own deeper attachment directory.
        reports = list(output.glob("*/coverage.opencover.xml"))
        if len(reports) != 1:
            raise ValueError(f"{project}: expected one OpenCover report, found {len(reports)}")

        run_modules = read_coverage(reports[0])
        for name in run_modules:
            built = production.get(name)
            if built is None or not filecmp.cmp(built, target.parent / built.name, shallow=False):
                raise ValueError(f"{project}: {name} does not match a Release production assembly")
        merge_coverage(merged, run_modules, reports[0])

    require_full_coverage(production.keys(), merged)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--detect", action="store_true")
    mode.add_argument("--results", type=Path)
    args = parser.parse_args()
    try:
        if args.detect:
            print(f"exists={str(detect_project(repository_files())).lower()}")
        else:
            run_coverage(args.results.resolve())
    except (OSError, ValueError, KeyError, ET.ParseError, subprocess.CalledProcessError) as error:
        sys.exit(f"ERROR: {error}")


if __name__ == "__main__":
    main()
