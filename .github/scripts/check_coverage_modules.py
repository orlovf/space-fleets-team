"""Ensure every production project appears in coverage reports."""

from pathlib import Path
import sys
import xml.etree.ElementTree as ET

projects = {
    project.stem
    for project in Path("src").rglob("*.csproj")
}

reports = list(
    Path("artifacts/coverage").rglob("coverage.cobertura.xml")
)

if not projects:
    sys.exit("ERROR: No production projects found.")

if not reports:
    sys.exit("ERROR: No coverage reports found.")

found = set()

for report in reports:
    root = ET.parse(report).getroot()

    for package in root.findall(".//package"):
        package_name = package.get("name", "")

        for project in projects:
            classes = package.findall(".//class")
            has_lines = any(
                cls.find(".//line") is not None
                for cls in classes
            )

            if has_lines and (
                package_name == project
                or package_name.startswith(project + ".")
            ):
                found.add(project)

    for cls in root.findall(".//class"):
        filename = cls.get("filename", "").replace("\\", "/")

        for project in projects:
            if (
                f"/src/{project}/" in "/" + filename
                and cls.find(".//line") is not None
            ):
                found.add(project)

missing = projects - found

print("Expected production projects:", sorted(projects))
print("Projects found in coverage:", sorted(found))

if missing:
    sys.exit(
        "ERROR: Missing coverage for: "
        + ", ".join(sorted(missing))
    )

print("Coverage module validation: PASS")
