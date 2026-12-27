"""Offline checks for full XCTest inventories and explicit, method-level retests."""
import copy
import unittest

from test_inventory import verified_cases


class ReportValidation(unittest.TestCase):
    def setUp(self):
        self.original = {
            "result": "Failed", "passedTests": 1, "failedTests": 2, "skippedTests": 0,
            "totalTestCount": 3, "device": {"modelName": "A", "osBuildNumber": "1"},
            "started": "2026-01-01T08:00:00+00:00", "finished": "2026-01-01T08:02:00+00:00",
            "tests": {"a": {"result": "Passed", "seconds": 1},
                      "b": {"result": "Failed", "seconds": 2},
                      "c": {"result": "Failed", "seconds": 3}},
        }
        self.current = set(self.original["tests"])
        self.retry = {
            "result": "Passed", "passedTests": 2, "failedTests": 0, "skippedTests": 0,
            "totalTestCount": 2, "device": dict(self.original["device"]),
            "started": "2026-01-01T08:03:00+00:00", "finished": "2026-01-01T08:04:00+00:00",
            "tests": {"b": {"result": "Passed", "seconds": 4},
                      "c": {"result": "Passed", "seconds": 5}},
        }

    def test_clean_run(self):
        self.assertEqual(verified_cases(self.retry, {"b", "c"}), self.retry["tests"])

    def test_retest_is_explicit_and_preserves_both_attempts(self):
        report = dict(self.original, retest=self.retry)
        before = copy.deepcopy(report)
        with self.assertRaises(ValueError):
            verified_cases(report, self.current)
        checked = verified_cases(report, self.current, include_retests=True)
        self.assertEqual(report, before)
        self.assertEqual(set(checked), self.current)
        self.assertTrue(all(case["result"] == "Passed" for case in checked.values()))
        self.assertEqual(checked["b"]["seconds"], 4)

    def test_invalid_attempts_cannot_be_replaced(self):
        bad = {"result": "Failed", "seconds": 1}
        good = {"result": "Passed", "seconds": 1}
        for changes in [
            {"device": {"modelName": "A", "osBuildNumber": "2"}},
            {"started": self.original["started"]},
            {"finished": self.retry["started"]},
            {"skippedTests": 1}, {"expectedFailures": 1}, {"passedTests": 3},
            {"tests": {"a": good, "b": good}},
            {"tests": {"b": good}, "totalTestCount": 1, "passedTests": 1},
            {"tests": {k: good for k in "abc"}, "totalTestCount": 3, "passedTests": 3},
            {"tests": {"b": good, "c": bad}, "result": "Failed", "passedTests": 1, "failedTests": 1},
            {"tests": {"b": good, "c": {"result": "Passed", "seconds": float("nan")}}},
            {"retest": self.retry},
        ]:
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                verified_cases(dict(self.original, retest={**self.retry, **changes}),
                               self.current, include_retests=True)
        for report in [self.original, dict(self.original, retest=self.retry, result="Passed"),
                       dict(self.original, retest=self.retry, skippedTests=1),
                       dict(self.original, retest=self.retry, totalTestCount=2)]:
            with self.subTest(report=report), self.assertRaises(ValueError):
                verified_cases(report, self.current, include_retests=True)


if __name__ == "__main__":
    unittest.main()
