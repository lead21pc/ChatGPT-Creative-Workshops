"""Step 1 structural parser and frozen migration-preservation checks.

Run: python -B -m unittest discover -s tests -p test_open_issues_normalization.py -v

BEGIN/END markers are nested, unique retrieval addresses. Body bytes are opaque.
Every child inherits its complete ancestor context through document:92.
These boundaries confer no standalone read proof, source authority or lifecycle.
No runtime imports this test-only parser. No SQL, lore interpretation or delivery.
The frozen baseline hash proves this migration; later authorized source edits
must deliberately revise the migration fixture instead of silently dropping it.
"""

import hashlib
from pathlib import Path
import re
import unittest

SOURCE = Path(__file__).resolve().parents[1] / "92_OPEN_ISSUES_CURRENT.md"
BASELINE_SHA256 = "C8C8A8F1D3B4DE5CDC21F8AE7DA0967967AFC3B7530BECF4298ABD41D00118D6"
NOTE = ('<!-- FTH92 NOTE Địa chỉ chỉ định vị cấu trúc, không cấp ID issue hoặc vòng đời mới. Mọi khối con phải giữ ngữ cảnh nhóm cha tới document:92. Step 1 vẫn đọc toàn tệp FULL_FILE; các ranh giới này chưa chứng nhận đọc độc lập. -->\n').encode('utf-8')
# Inclusive baseline line ranges -> deepest containing retrieval address.
# Ancestors remain mandatory context. This maps blanks as well as material text.
CONTENT_MAP = ((1, 6, 'document:92'),
 (7, 49, 'group:world-meta-giant'),
 (50, 57, 'index:domain-records'),
 (58, 63, 'constraint:processing'),
 (64, 75, 'constraint:old-canon-quarantine'),
 (76, 84, 'group:user-resolution'),
 (85, 97, 'group:implementation-details'),
 (98, 118, 'group:rf-academy-mc4-cross-world'),
 (119, 130, 'group:ml-interfaces'),
 (131, 141, 'group:aviation-rf-airspace'),
 (142, 149, 'group:institution-technology-guest'),
 (150, 210, 'group:civil-baseline'),
 (211, 226, 'group:undie-revamp'),
 (227, 232, 'group:mc2-academy'),
 (233, 238, 'group:mc2-pathway'),
 (239, 256, 'group:mc2-pathway-001'),
 (257, 271, 'group:mc2-pathway-002'),
 (272, 288, 'group:mc2-pathway-003'),
 (289, 312, 'group:mc2-pathway-004'),
 (313, 335, 'group:mc2-pathway-005'),
 (336, 353, 'group:mc2-pathway-006'),
 (354, 371, 'group:mc2-pathway-007'),
 (372, 388, 'group:mc2-pathway-008'),
 (389, 405, 'group:mc2-pathway-009'),
 (406, 420, 'group:mc2-pathway-010'),
 (421, 437, 'group:mc2-pathway'),
 (438, 441, 'constraint:coverage'),
 (442, 469, 'group:rf-power'),
 (470, 511, 'group:matriarch-saints-fresh'),
 (512, 522, 'group:hoa-nguyet-principles'),
 (523, 575, 'group:hoa-nguyet-name-geography'),
 (576, 625, 'index:ml-post-creed'),
 (626, 627, 'group:domain-questions'),
 (628, 647, 'group:terminal-industry'),
 (648, 703, 'group:metafiction-narrators'),
 (704, 753, 'group:aviation-af-academy'),
 (754, 769, 'group:ml-domain-questions'),
 (770, 780, 'group:mc2-proposals'),
 (781, 786, 'group:cross-domain-questions'),
 (787, 810, 'group:rumor-ml-clash2'))
MARKER = re.compile(rb"<!-- FTH92 (BEGIN|END) ((?:document|group|constraint|index):[a-z0-9]+(?:-[a-z0-9]+)*) -->\n")
ID = re.compile(rb"\bAF(?:-[A-Z0-9]+)+-\d{3}\b")


def parse(data):
    """Return lossless tokens, units, baseline body and per-line ownership."""
    tokens, units, stack, body, ownership = [], {}, [], [], []
    note_count = 0
    closed = False
    for line in data.splitlines(keepends=True):
        match = MARKER.fullmatch(line)
        if match:
            operation, raw_address = match.groups()
            address = raw_address.decode("ascii")
            if operation == b"BEGIN":
                if closed or address in units:
                    raise ValueError("Duplicate address or content after root")
                if not stack and (units or address != "document:92"):
                    raise ValueError("Exactly one document:92 root required")
                if stack and address.startswith("document:"):
                    raise ValueError("Nested document")
                units[address] = {"parent": stack[-1] if stack else None,
                                  "start": len(body)+1, "end": None}
                stack.append(address)
            else:
                if not stack or stack.pop() != address:
                    raise ValueError("Mismatched END")
                unit = units[address]
                unit["end"] = len(body)
                if unit["end"] < unit["start"]:
                    raise ValueError("Empty block")
                if not stack:
                    closed = True
            tokens.append(("marker", line))
        elif line == NOTE:
            if stack != ["document:92"] or body or note_count:
                raise ValueError("Invalid NOTE position or duplication")
            note_count += 1
            tokens.append(("note", line))
        elif re.fullmatch(rb"<!-- FTH92 (?:CONTRACT GROUP_CLOSURE_V1|CONTEXT (?:[a-z]+:[a-z0-9-]+)(?: [a-z]+:[a-z0-9-]+)*|REQUIRE (?:[a-z]+:[a-z0-9-]+)(?: [a-z]+:[a-z0-9-]+)*|FULL_FILE|DESCRIPTION [^\r\n]+) -->\n", line):
            if not stack:
                raise ValueError("Step 2 metadata outside block")
            tokens.append(("metadata", line))
        else:
            if b"FTH92" in line or not stack:
                raise ValueError("Malformed marker or uncontained content")
            tokens.append(("body", line))
            body.append(line)
            ownership.append(stack[-1])
    if stack or not closed or note_count != 1:
        raise ValueError("Unclosed document or missing NOTE")
    return tokens, units, b"".join(body), ownership


def render(tokens):
    return b"".join(line for kind, line in tokens)


def context_chain(units, address):
    """Containment only; callers must not treat a leaf as independent."""
    result = []
    while address is not None:
        result.append(address)
        address = units[address]["parent"]
    return result


def existing_id_locations(body, ownership):
    """Literal ID mentions -> containing blocks, without inferring relations."""
    locations = {}
    for line, address in zip(body.splitlines(keepends=True), ownership):
        for identifier in ID.findall(line):
            locations.setdefault(identifier.decode(), set()).add(address)
    # The existing source explicitly maps III.1-10 to this existing ID range.
    declaration = "ID nhóm AF-MC2-OPEN-001–010 tương ứng III.1–10.".encode()
    if declaration not in body:
        raise ValueError("Missing explicit MC2 range mapping")
    for number in range(1, 11):
        address = f"group:mc2-pathway-{number:03d}"
        if address not in ownership:
            raise ValueError("Missing MC2 group")
        locations.setdefault(f"AF-MC2-OPEN-{number:03d}", set()).add(address)
    return locations


class NormalizationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = SOURCE.read_bytes()
        cls.tokens, cls.units, cls.body, cls.ownership = parse(cls.data)

    def test_lossless_round_trip_and_baseline(self):
        self.assertEqual(render(self.tokens), self.data)
        self.assertEqual(hashlib.sha256(self.body).hexdigest().upper(),
                         BASELINE_SHA256)

    def test_complete_line_mapping_and_context(self):
        cursor = 1
        for start, end, address in CONTENT_MAP:
            self.assertEqual(start, cursor)
            self.assertEqual(self.ownership[start-1:end], [address]*(end-start+1))
            self.assertEqual(context_chain(self.units, address)[-1], "document:92")
            cursor = end+1
        self.assertEqual(cursor-1, len(self.body.splitlines()))
        self.assertEqual(set(self.units), {a for _, _, a in CONTENT_MAP})
        # All bytes, including unnamed questions/constraints/provenance, are mapped.
        self.assertEqual(len(self.ownership), len(self.body.splitlines()))

    def test_existing_ids_and_mc2_addresses(self):
        locations = existing_id_locations(self.body, self.ownership)
        self.assertEqual(set(ID.findall(self.data)), set(ID.findall(self.body)))
        for identifier in ("AF-OPEN-001", "AF-OPEN-009", "AF-OPEN-010",
                           "AF-OPEN-015", "AF-OPEN-028", "AF-TECH-001",
                           "AF-TECH-002", "AF-CR-OPEN-001",
                           "AF-CR-OPEN-006", "AF-CR-OPEN-007"):
            self.assertIn(identifier, locations)
        for number in range(1,11):
            address = f"group:mc2-pathway-{number:03d}"
            self.assertIn(address, locations[f"AF-MC2-OPEN-{number:03d}"])
            self.assertEqual(context_chain(self.units, address),
                             [address, "group:mc2-pathway", "document:92"])

    def test_reject_malformed_structure(self):
        mutations = [
            self.data.replace(b"<!-- FTH92 END document:92 -->\n", b""),
            self.data.replace(b"<!-- FTH92 END group:world-meta-giant -->",
                              b"<!-- FTH92 END group:wrong -->"),
            self.data.replace(b"BEGIN index:domain-records", b"BEGIN group:world-meta-giant"),
            self.data.replace(b"BEGIN group:world-meta-giant", b"BEGIN bad address"),
            self.data.replace(NOTE, b""),
            self.data.replace(NOTE, NOTE+NOTE),
            b"uncontained\n"+self.data,
            self.data+b"uncontained\n",
        ]
        for data in mutations:
            with self.subTest(mutation=data[:60]):
                with self.assertRaises(ValueError):
                    parse(data)

    def test_detect_content_status_reference_and_boundary_mutations(self):
        for old, new in [
            (b"UNKNOWN / OPEN", b"FALSE / OPEN"),
            (b"PARTIALLY RESOLVED", b"RESOLVED"),
            (b"AF-OPEN-001", b"AF-OPEN-999"),
            (b"AF-CX-017", b"AF-CX-999"),
            (b"SUPERSEDED", b""),
        ]:
            changed = self.data.replace(old, new, 1)
            self.assertNotEqual(changed, self.data)
            _, _, body, _ = parse(changed)
            self.assertNotEqual(hashlib.sha256(body).hexdigest().upper(),
                                BASELINE_SHA256)
        # Balanced markers can still assign the wrong context; CONTENT_MAP detects it.
        changed = self.data.replace(b"BEGIN group:world-meta-giant", b"BEGIN group:renamed")
        changed = changed.replace(b"END group:world-meta-giant", b"END group:renamed")
        _, _, _, ownership = parse(changed)
        self.assertNotEqual(ownership, self.ownership)


if __name__ == "__main__":
    unittest.main()
