"""Check process aggregation and ratio direction using independent JIT jobs."""

import csv
import tempfile
import unittest
from pathlib import Path

from analyze_benchmarks import read_measurements, summarize, validate_ci


class BenchmarkAnalysisTests(unittest.TestCase):
    """Exercise noisy distributions and incomplete timing artifacts."""

    def test_jobs_and_processes_stay_separate(self):
        """A bimodal process distribution must survive aggregation and raise a warning."""
        cases = {
            ("Fixture", "TieredPGO", "", "LuminPackSerialize"): {"launches": {1: [2, 2], 2: [4, 4]}, "allocated": "0"},
            ("Fixture", "TieredPGO", "", "NinoSerialize"): {"launches": {1: [4], 2: [4]}, "allocated": "0"},
            ("Fixture", "FullOpts", "", "LuminPackSerialize"): {"launches": {1: [8], 2: [8]}, "allocated": "0"},
            ("Fixture", "FullOpts", "", "NinoSerialize"): {"launches": {1: [4], 2: [4]}, "allocated": "0"},
        }
        report, warnings = summarize(cases, 1.1)
        self.assertEqual(len(warnings), 1)
        self.assertIn("2.000, 4.000", report)
        self.assertIn("| 0.7500 | 0.5000 - 1.0000 |", report)
        self.assertIn("| 2.0000 | 2.0000 - 2.0000 |", report)

    def test_protobuf_ratios_have_explicit_numerators(self):
        """The wire comparison is independent of native timings and method enumeration order."""
        cases = {("SimpleBenchmark", "TieredPGO-Satori", "", library + operation):
                 {"launches": {1: [ns], 2: [ns]}, "allocated": "0"}
                 for library, ns in (("LuminPackProtobuf", 6), ("ProtobufNet", 12), ("LuminPack", 3), ("Nino", 4))
                 for operation in ("Serialize", "Deserialize")}
        report, _ = summarize(cases, 1.1)
        for op in ("Serialize", "Deserialize"):
            self.assertIn(f"| LuminPackProtobuf{op} | {op} | ProtobufNet{op} | 0.5000 |", report)
            self.assertIn(f"| LuminPack{op} | {op} | Nino{op} | 0.7500 |", report)
            self.assertIn(f"| LuminPack{op} | {op} | LuminPackProtobuf{op} | 0.5000 |", report)

    def test_ci_requires_complete_satori_measurements(self):
        """Local filters may select fewer methods, while CI requires both readers and writers."""
        job = "FullOpts-Satori"
        cases = {}
        for fixture in ("SimpleBenchmark", "SerializeBenchmark", "PolymorphismBenchmark", "JsonBenchmark"):
            libraries = ["LuminPack", "Nino", "MemoryPack", "MessagePack"]
            if fixture != "JsonBenchmark":
                libraries += ["LuminPackProtobuf", "ProtobufNet"]
            for library in libraries:
                for operation in ("Serialize", "Deserialize"):
                    cases[fixture, job, "", library + operation] = {"launches": {i: [1] * 15 for i in range(1, 4)}}
        validate_ci(cases, "main", "fullopts")
        with self.assertRaisesRegex(ValueError, "TieredPGO-Satori"):
            validate_ci(cases, "main", "both")
        key = "SerializeBenchmark", job, "", "ProtobufNetDeserialize"
        cases[key]["launches"][1].pop()
        with self.assertRaisesRegex(ValueError, "3 launches"):
            validate_ci(cases, "main", "fullopts")
        del cases[key]
        with self.assertRaisesRegex(ValueError, "ProtobufNetDeserialize"):
            validate_ci(cases, "main", "fullopts")

    def test_ci_dom_requires_the_selected_satori_jobs(self):
        """Do not accept a fallback runtime or a missing DOM method."""
        cases = {("JsonDomBenchmark", job, "", f"Method{i}"):
                 {"launches": {index: [1] * 15 for index in range(1, 4)}}
                 for job in ("FullOpts-Satori", "TieredPGO-Satori") for i in range(24)}
        validate_ci(cases, "dom", "both")
        key = "JsonDomBenchmark", "TieredPGO-Satori", "", "Method0"
        cases["JsonDomBenchmark", "TieredPGO", "", "Method0"] = cases[key]
        with self.assertRaisesRegex(ValueError, "Expected the dom suite"):
            validate_ci(cases, "dom", "both")
        del cases["JsonDomBenchmark", "TieredPGO", "", "Method0"]
        del cases[key]
        with self.assertRaisesRegex(ValueError, "Incomplete JsonDomBenchmark"):
            validate_ci(cases, "dom", "both")

    def test_dom_pairs_only_matching_operations(self):
        """Keep parsing out of the repeated lookup comparison."""
        cases = {
            ("JsonDomBenchmark", "FullOpts", "", name): {"launches": {1: [ns], 2: [ns]}, "allocated": "0"}
            for name, ns in (("LuminPackLookup", 2), ("SystemTextJsonLookup", 4),
                             ("LuminPackParseLookup", 60), ("SystemTextJsonParseLookup", 30))
        }
        report, warnings = summarize(cases, 1.1)
        self.assertEqual(warnings, [])
        self.assertIn("| Lookup | SystemTextJsonLookup | 0.5000 |", report)
        self.assertIn("| ParseLookup | SystemTextJsonParseLookup | 2.0000 |", report)
        self.assertNotIn("| Lookup | SystemTextJsonParseLookup |", report)

    def test_dom_variants_share_category_baselines(self):
        """Report each variant alongside the ordinary method without crossing jobs."""
        variants = (("IndexedEdit", "Edit"), ("ReuseMessages", "Messages"),
                    ("TypedInt32", "WalkInt32"), ("TypedDouble", "WalkDouble"))
        cases = {}
        for variant, category in variants:
            for method, ns in (("LuminPack" + variant, 2), ("LuminPack" + category, 4),
                               ("SystemTextJson" + category, 8)):
                cases[("Bench.JsonDomBenchmark", "FullOpts", "", method)] = {
                    "launches": {1: [ns], 2: [ns]}, "allocated": "0"}
        report, warnings = summarize(cases, 1.1)
        self.assertEqual(warnings, [])
        for variant, category in variants:
            self.assertIn(f"| {variant} | SystemTextJson{category} | 0.2500 |", report)
            self.assertIn(f"| {category} | SystemTextJson{category} | 0.5000 |", report)

        cases[("Bench.JsonDomBenchmark", "TieredPGO", "", "LuminPackIndexedEdit")] = {
            "launches": {1: [2]}, "allocated": "0"}
        with self.assertRaisesRegex(ValueError, "Missing DOM baseline SystemTextJsonEdit"):
            summarize(cases, 1.1)

    def test_single_process_is_inconclusive(self):
        """Repeated samples in one process do not establish cross-process stability."""
        cases = {("Fixture", "Job", "", "LuminPackDeserialize"): {"launches": {1: [1, 1, 1]}, "allocated": "32"}}
        report, warnings = summarize(cases, 1.1)
        self.assertIn("insufficient processes", report)
        self.assertEqual(warnings, [])

    def test_csv_keeps_actual_samples_and_rejects_empty_results(self):
        """Remove measured overhead while retaining every actual workload sample."""
        columns = ["Target_Type", "Job_Id", "Params", "Target_Method", "Allocated_Bytes", "Measurement_LaunchIndex",
                   "Measurement_IterationMode", "Measurement_IterationStage", "Measurement_Operations", "Measurement_Nanoseconds"]
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "measurements.csv"
            with path.open("w", newline="", encoding="utf-8") as stream:
                writer = csv.writer(stream)
                writer.writerow(columns)
                for mode, stage, ns in (("Workload", "Warmup", 999), ("Overhead", "Actual", 10),
                                        ("Workload", "Result", 999), ("Workload", "Actual", 20)):
                    writer.writerow(["Fixture", "Job", "", "LuminPackSerialize", "0", 1, mode, stage, 10, ns])
            cases = read_measurements([path])
            self.assertEqual(cases[("Fixture", "Job", "", "LuminPackSerialize")]["launches"], {1: [1]})
            other_host = Path(directory) / "other-host.csv"
            other_host.write_bytes(path.read_bytes())
            with self.assertRaisesRegex(ValueError, "each host and run separately"):
                read_measurements([path, other_host])
            with self.assertRaises(ValueError):
                read_measurements([])


if __name__ == "__main__":
    unittest.main()
