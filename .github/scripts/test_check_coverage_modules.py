from contextlib import redirect_stdout
import io
from pathlib import Path
import tempfile
import unittest
import xml.etree.ElementTree as ET

from check_coverage_modules import (
    SETTINGS,
    detect_project,
    merge_coverage,
    read_coverage,
    require_full_coverage,
)


class CoverageTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = Path(directory.name)

    @staticmethod
    def sequence(hits, *, line=3, column=1, end_line=None, offset=None):
        point = dict(vc=str(hits), sl=str(line), sc=str(column),
                     el=str(end_line or line), ec=str(column + 1))
        if offset is not None:
            point["offset"] = str(offset)
        return point

    def report(self, filename, name="Fleet", sequences=None, branches=(1, 0), offset=10, file_id="1"):
        if sequences is None:
            sequences = (self.sequence(1),)
        root = ET.Element("CoverageSession")
        ET.SubElement(
            root, "Summary", numSequencePoints=str(len(sequences)),
            visitedSequencePoints=str(sum(int(point["vc"]) > 0 for point in sequences)),
            numBranchPoints=str(len(branches)),
            visitedBranchPoints=str(sum(bool(hit) for hit in branches)),
        )
        modules = ET.SubElement(root, "Modules")
        if name is not None:
            module = ET.SubElement(modules, "Module")
            ET.SubElement(module, "ModuleName").text = name
            ET.SubElement(ET.SubElement(module, "Files"), "File", uid=file_id, fullPath="/src/Fleet.cs")
            methods = ET.SubElement(ET.SubElement(ET.SubElement(module, "Classes"), "Class"), "Methods")
            method = ET.SubElement(methods, "Method")
            ET.SubElement(method, "Name").text = "System.Int32 Fleet::Score(System.Boolean)"
            sequence = ET.SubElement(method, "SequencePoints")
            for index, point in enumerate(sequences):
                ET.SubElement(sequence, "SequencePoint", fileid=file_id, ordinal=str(index), **point)
            points = ET.SubElement(method, "BranchPoints")
            for index, hits in enumerate(branches):
                ET.SubElement(
                    points, "BranchPoint", fileid=file_id, sl="3", vc=str(hits),
                    offset=str(offset), path=str(index), ordinal=str(index),
                )
        report = self.directory / filename
        ET.ElementTree(root).write(report)
        return report

    def coverage(self, *reports, expected=("Fleet",), output=None):
        merged = {}
        for report in reports:
            merge_coverage(merged, read_coverage(report), report)
        if output is None:
            output = io.StringIO()
        with redirect_stdout(output):
            require_full_coverage(set(expected), merged)
        return output.getvalue()

    def test_complementary_coverage_from_two_runs(self):
        self.coverage(
            self.report("a.xml"),
            self.report("b.xml", sequences=(self.sequence(0),), branches=(0, 1), file_id="2"),
        )

    def test_distinct_points_on_same_line_count_as_one_line(self):
        for sequences in (
            (self.sequence(1, offset=0), self.sequence(1, offset=8)),
            (self.sequence(1), self.sequence(1, column=9)),
            (self.sequence(1), self.sequence(1)),
        ):
            with self.subTest(sequences=sequences):
                report = self.report("a.xml", sequences=sequences, branches=())
                self.assertIn("Fleet: line coverage 1/1", self.coverage(report))

    def test_partial_line_requires_hits_on_both_points_across_runs(self):
        first = self.report("a.xml", sequences=(
            self.sequence(1, offset=0), self.sequence(0, offset=8),
            self.sequence(1, line=4, offset=16),
        ), branches=())
        second = self.report("b.xml", sequences=(
            self.sequence(1, offset=8), self.sequence(0, offset=0),
            self.sequence(0, line=4, offset=16),
        ), branches=())
        output = io.StringIO()
        with self.assertRaisesRegex(ValueError, r"100%: Fleet \(line\)$"):
            self.coverage(first, first, output=output)
        self.assertIn("Fleet: line coverage 1/2", output.getvalue())
        self.assertIn("Fleet: line coverage 2/2", self.coverage(first, second))

    def test_sequence_span_counts_each_line_once(self):
        report = self.report("a.xml", sequences=(
            self.sequence(1, end_line=5), self.sequence(1, line=4),
        ), branches=())
        self.assertIn("Fleet: line coverage 3/3", self.coverage(report))

    def test_repeated_hits_on_same_branch_do_not_cover_other_branch(self):
        with self.assertRaisesRegex(ValueError, r"100%: Fleet \(branch\)$"):
            self.coverage(self.report("a.xml"), self.report("b.xml"))

    def test_uncovered_line_fails(self):
        with self.assertRaisesRegex(ValueError, r"Fleet \(line\)"):
            self.coverage(self.report("a.xml", sequences=(self.sequence(0),), branches=(1, 1)))

    def test_inconsistent_sequence_point_details_fail(self):
        first = self.report("a.xml", sequences=(self.sequence(1, offset=0),), branches=())
        for changed in (self.sequence(1, offset=8), self.sequence(1, offset=0, column=2)):
            with self.subTest(changed=changed), self.assertRaisesRegex(ValueError, "inconsistent instrumented points"):
                self.coverage(first, self.report("b.xml", sequences=(changed,), branches=()))

    def test_duplicate_sequence_point_inside_one_report_fails(self):
        point = self.sequence(1, offset=0)
        report = self.report("a.xml", sequences=(point, point), branches=())
        with self.assertRaisesRegex(ValueError, "duplicate coverage point"):
            self.coverage(report)

    def test_inconsistent_points_at_the_same_line_fail(self):
        with self.assertRaisesRegex(ValueError, "inconsistent instrumented points"):
            self.coverage(self.report("a.xml"), self.report("b.xml", branches=(0, 1), offset=20))

    def test_module_names_require_exact_match(self):
        helper = self.report("a.xml", name="Fleet.Helper", branches=())
        with self.assertRaisesRegex(ValueError, r"missing: \['Fleet'\]"):
            self.coverage(helper, expected=("Fleet", "Fleet.Helper"))

    def test_empty_report_and_empty_module_fail(self):
        with self.assertRaisesRegex(ValueError, "no production modules"):
            self.coverage(self.report("a.xml", name=None))
        with self.assertRaisesRegex(ValueError, "no coverable lines"):
            self.coverage(self.report("b.xml", sequences=(), branches=()))

    def test_branchless_module_can_pass(self):
        self.coverage(self.report("a.xml", branches=()))

    def test_truncated_branch_points_fail(self):
        report = self.report("a.xml", branches=(1, 1))
        xml = ET.parse(report)
        points = xml.find(".//BranchPoints")
        points.remove(points[0])
        xml.write(report)
        with self.assertRaisesRegex(ValueError, "branch points disagree"):
            self.coverage(report)

    def test_harness_only_detection(self):
        self.assertFalse(detect_project({Path("AGENTS.md")}))
        self.assertTrue(detect_project({Path("SpaceFleets.slnx")}))
        for path in ("outside/Game.cs", "other/Test.fsproj", "nested/Game.sln"):
            with self.subTest(path=path), self.assertRaisesRegex(ValueError, "without SpaceFleets.slnx"):
                detect_project({Path(path)})

    def test_runsettings_collect_open_cover(self):
        settings = ET.parse(SETTINGS)
        self.assertEqual(settings.findtext(".//DataCollector/Configuration/Format"), "opencover")
        self.assertEqual(settings.findtext(".//TreatNoTestsAsError"), "true")


if __name__ == "__main__":
    unittest.main()
