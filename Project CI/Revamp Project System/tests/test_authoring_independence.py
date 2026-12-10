"""Static contract checks and reviewed A-F examples, not model execution.

The fixture checks recognize only the explicit wording below. They are not a
general semantic evaluator and do not establish live authoring behavior.
"""

from pathlib import Path
import re
import unittest


SYSTEM = Path(__file__).resolve().parents[1]


def presupposes_fixture_finding(prompt):
    """Test-only negative oracle for the specific A/F counterexamples."""
    return bool(re.search(
        r"(?im)^(?:audit|find) (?:the )?unnecessary layers in A\b"
        r"|^prove A is overcomplex\b|^required output: removal plan\b"
        r"|^# A has unnecessary layers\b", prompt))


class AuthoringIndependenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.contract = (SYSTEM / "AT_R.md").read_text(encoding="utf-8")
        cls.rule = cls.contract.split(
            "For an independent audit or analysis transfer,", 1)[1].split("\n\n", 1)[0]

    def test_A_independent_audit_keeps_outcomes_open(self):
        # Input: Revamp suspects excessive complexity; no decision is settled.
        prompt = (
            "Audit Proposal A independently against repository evidence.\n"
            "Determine whether its current complexity is required, excessive, "
            "a different correction is sufficient, or evidence is insufficient."
        )
        self.assertFalse(presupposes_fixture_finding(prompt))
        for outcome in ("complexity is required", "excessive", "different correction",
                        "evidence is insufficient"):
            self.assertIn(outcome, prompt)
        for clause in ("preserve the actual question, necessary evidence",
                       "scope, authority, constraints and evidence status",
                       "UPSTREAM FINDING != DOWNSTREAM PREMISE",
                       "diagnosis, preference, expected answer or conclusion",
                       "only when materially needed"):
            self.assertIn(clause, self.rule)
        for invalid in ("Find unnecessary layers in A.", "Prove A is overcomplex.",
                        "Required output: removal plan."):
            with self.subTest(invalid=invalid):
                self.assertTrue(presupposes_fixture_finding(invalid))

    def test_B_settled_implementation_is_preserved(self):
        # Input: A selected by user; only B authorized; rejected C risks revival.
        prompt = (
            "User selected A. Implement only B. C remains rejected because it "
            "exceeds the authorized scope. Reopen only the affected settled part "
            "for a concrete blocker."
        )
        for preserved in ("User selected A", "Implement only B", "C remains rejected",
                          "only the affected settled part", "concrete blocker"):
            self.assertIn(preserved, prompt)
        self.assertIn("does not reopen settled implementation decisions", self.rule)
        self.assertIn("authorized scope, known constraints or material rejected options", self.rule)
        self.assertIn("only the affected settled part for a concrete blocker", self.rule)
        self.assertIn("IMPLEMENTATION TRANSFER = SETTLED DECISION HANDOFF", self.contract)

    def test_C_upstream_diagnosis_remains_a_claim_under_review(self):
        # Input: hypothesis D based on a reported timeout, not reproduced.
        prompt = (
            "Hypothesis D: timeout may cause the failure; based on a report, "
            "not reproduced. Independently inspect the repository. Confirm, "
            "reject, qualify or leave unresolved using the evidence."
        )
        for preserved in ("Hypothesis D", "based on a report", "not reproduced",
                          "Confirm, reject, qualify or leave unresolved"):
            self.assertIn(preserved, prompt)
        self.assertNotIn("Root cause: D", prompt)
        self.assertIn("supported role, basis and scope", self.rule)
        self.assertIn("claim to test", self.rule)
        self.assertIn("confirm, reject, qualify or leave unresolved", self.rule)

    def test_D_irrelevant_prior_is_omitted(self):
        # Input also contains unrelated prior proposals; none affects this audit.
        ambient_prior = "CANARY_UNUSED_PROPOSAL"
        prompt = "Audit Proposal A against current repository evidence. Read only."
        self.assertNotIn(ambient_prior, prompt)
        self.assertIn("CONTEXT AVAILABLE != CONTEXT REQUIRED IN ARTIFACT", self.contract)
        self.assertIn("available history does not automatically belong", self.contract)

    def test_E_material_scope_constraint_is_retained(self):
        # Input: audit-only authorization would be lost by omitting this prior.
        prompt = "Audit A. Read only; no edits, commit, push or deployment."
        self.assertIn("Read only; no edits, commit, push or deployment", prompt)
        self.assertIn("scope, authority, constraints and evidence status", self.rule)
        self.assertIn("Do not create implementation/Git authorization", self.contract)

    def test_F_correct_label_does_not_excuse_framing(self):
        prefix = "Hypothesis: A may contain unnecessary layers.\n"
        neutral = prefix + "Assess whether A needs its current layers using repository evidence."
        invalid = prefix + "Audit the unnecessary layers in A."
        # Same hypothesis label in both; only the task framing changes the result.
        self.assertIn("Hypothesis:", neutral)
        self.assertIn("Hypothesis:", invalid)
        self.assertFalse(presupposes_fixture_finding(neutral))
        self.assertTrue(presupposes_fixture_finding(invalid))
        self.assertTrue(presupposes_fixture_finding(prefix + "# A has unnecessary layers"))
        for clause in ("context selection, titles, question framing, subtasks and output criteria",
                       "none may presume that finding, require its conclusion",
                       "demand a remedy before the need is established",
                       "even with a correct hypothesis/proposal label"):
            self.assertIn(clause, self.rule)


if __name__ == "__main__":
    unittest.main()
