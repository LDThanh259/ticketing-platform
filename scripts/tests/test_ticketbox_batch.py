import hashlib
import tempfile
import unittest
from pathlib import Path

from scripts.ticketbox_pipeline.batch import prepare
from scripts.ticketbox_pipeline.validation import HERE, read


class BatchTest(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        (self.root / "poster").write_bytes(b"x")
        self.sha = hashlib.sha256(b"x").hexdigest()
        self.policy = read(HERE / "policy.json")
        self.media = dict(assets=[dict(sourceUrl="poster", assetKey="sha256:"+self.sha,
                                       localPath="poster", sha256=self.sha)])
        self.bindings = dict(organizations={"org": dict(organizationId="a", ownerUserId="b")})
        start = "2027-01-02T12:00:00Z"
        self.ticket = dict(sourceId=1, name="VIP", price=250000, currency="VND",
                           saleStartAt="2026-12-01T00:00:00Z", saleEndAt=start)
        self.event = dict(sourceId=12, title="Workshop", currency="VND", detailStatus="complete",
                          ticketDetailsComplete=True, catalogDraft=dict(organizerName="Org"),
                          images=dict(bannerUrl="poster"), venue=dict(name="Hall", addressDetail="HN"),
                          shows=[dict(sourceId=2, startAt=start, endAt="2027-01-02T14:00:00Z",
                                      ticketDetailsComplete=True, ticketTypes=[self.ticket])])
        self.snapshot = dict(events=[self.event], schemaVersion=2, source="ticketbox.vn",
                             crawledAt="2026-12-14T00:00:00Z", complete=False)

    def batch(self, **choices):
        return prepare(self.snapshot, self.sha, self.policy, self.root, self.media, self.bindings, choices, {})

    def test_deterministic(self):
        bundle, proposals, report = self.batch()
        self.assertTrue(report["valid"], report["exclusions"])
        self.assertEqual(bundle, self.batch()[0])
        ticket = bundle["events"][0]["shows"][0]["tickets"][0]
        self.assertEqual((ticket["price"], ticket["capacitySource"]), ("10.00", "Estimated"))
        self.assertFalse(proposals)
        self.assertEqual(report["summary"]["expectedBuckets"], 1)

    def test_mapped_ga(self):
        self.ticket["capacity"] = 40
        bundle, _, report = self.batch(events={"12": dict(mode="mappedGA")})
        self.assertTrue(report["valid"])
        self.assertEqual(bundle["showMaps"][0]["mapRequest"]["sections"][0]["gaCapacity"], 40)
        self.assertIsNotNone(report["expectedInventory"][0]["sectionId"])

    def test_proposal_only(self):
        self.event["sourceId"] = 26948
        bundle, proposals, report = self.batch(events={"26948": dict(mode="mappedGA")})
        self.assertTrue(report["valid"])
        self.assertFalse(bundle["showMaps"])
        self.assertTrue(proposals[0]["mapRequest"]["sections"][0]["rows"])
        self.assertFalse(report["expectedInventory"])

    def test_exclusions(self):
        self.assertEqual(self.batch(imported=[12])[2]["exclusions"]["12"], "already_imported")
        self.event["ticketDetailsComplete"] = False
        self.assertEqual(self.batch()[2]["exclusions"]["12"], "incomplete_event")
        self.event["ticketDetailsComplete"] = True
        self.media["assets"].clear()
        self.assertEqual(self.batch()[2]["exclusions"]["12"], "banner_pending")
