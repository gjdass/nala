import unittest

from timings import report


class TimingReportTests(unittest.TestCase):
    def test_groups_cases_without_publishing_arguments_or_output(self):
        trx = """<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="1" duration="00:00:01.5000000" testName="private">
              <Output><StdOut>private</StdOut></Output>
            </UnitTestResult>
            <UnitTestResult testId="2" duration="00:00:00.5000000"/>
          </Results>
          <TestDefinitions>
            <UnitTest id="1"><TestMethod className="Nala.Tests.Api.FooTests" name="Check(private)"/></UnitTest>
            <UnitTest id="2"><TestMethod className="Nala.Tests.Api.FooTests" name="Other"/></UnitTest>
          </TestDefinitions>
          <ResultSummary outcome="Completed"><Counters total="2" executed="2"/></ResultSummary>
        </TestRun>"""
        phases = ("API startup\t2\t1200\nprivate\t1\t100\nDatabase creation\t3\t15\n"
                  "PostgreSQL startup\t1\t500\nPostgreSQL teardown\t1\t20\n"
                  "Migration SQL\t3\t25\nTemplate setup\t1\t60\n")
        summary = report(trx, phases, 3500)
        self.assertNotIn("Incomplete", summary)
        self.assertIn("Api.FooTests | 2 | 2.000", summary)
        self.assertIn("FooTests.Check", summary)
        self.assertIn("Outside cases | 1.500", summary)
        self.assertIn("API startup | 2 | 1.200", summary)
        self.assertNotIn("private", summary)

    def test_incomplete_results_never_echo_input(self):
        for trx in ("", "<private", "<TestRun><Results/></TestRun>"):
            summary = report(trx, "", None)
            self.assertIn("Incomplete", summary)
            self.assertNotIn("private", summary)

    def test_failed_run_keeps_timings_and_omits_failure_details(self):
        trx = """<TestRun>
          <Results>
            <UnitTestResult testId="1" duration="00:00:03" outcome="Failed">
              <Output><ErrorInfo><Message>private</Message></ErrorInfo></Output>
            </UnitTestResult>
          </Results>
          <TestDefinitions>
            <UnitTest id="1"><TestMethod className="Nala.Tests.Sql.BarTests" name="Read"/></UnitTest>
          </TestDefinitions>
          <ResultSummary outcome="Failed"><Counters total="2" executed="1"/></ResultSummary>
        </TestRun>"""
        summary = report(trx, "", 4000)
        self.assertIn("Incomplete", summary)
        self.assertIn("Sql.BarTests.Read | 3.000", summary)
        self.assertNotIn("private", summary)
