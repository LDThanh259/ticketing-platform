import hashlib
import tempfile
import unittest
from pathlib import Path
from uuid import UUID

from jsonschema import Draft202012Validator
from scripts.ticketbox_pipeline.validation import HERE, read, validate


def uid(n):
    return str(UUID(int=n))


class PipelineTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "img").write_bytes(b"image")
        digest = hashlib.sha256(b"image").hexdigest()
        key = "sha256:" + digest
        self.policy = read(HERE / "policy.json")
        start, end = "2027-01-10T10:00:00Z", "2027-01-10T11:00:00Z"
        self.ticket = dict(clientId=uid(4), ticketSourceKey="1:s:t", name="GA", description="",
                           price="4.00", sourcePriceVnd="100000", currency="USD", capacity=1,
                           minPerOrder=1, maxPerOrder=1, saleStartAt=start, saleEndAt=end,
                           salesMode="GeneralAdmission", seatMapSectionId=None, seatDefinitionIds=[])
        show = dict(clientId=uid(3), sourceKey="1:s", startAt=start, endAt=end,
                    ticketDetailsComplete=True, tickets=[self.ticket])
        target = dict(currency="USD", mode="Offline", exchangeRateVndPerUsd="25000")
        self.event = dict(clientId=uid(2), sourceId="1", sourceKey="ticketbox.vn:1", title="Demo",
                          targetOrganizerKey="org", targetOrganizationExternalKey=uid(7),
                          venueClientId=uid(1), categorySlugs=["stage-art"], status="Draft",
                          description="", organizerName="Org", organizerInfo="", bannerAssetKey=key,
                          startAt=start, endAt=end, shows=[show], draftOnly=False,
                          sourceDetailStatus="complete", sourceTicketDetailsComplete=True, **target)
        self.section = dict(id=uid(5), type=0, name="GA", points=[0, 0, 10, 0, 0, 10], rows=[], gaCapacity=1)
        layout = dict(eventSourceId="1", eventClientId=uid(2), showClientId=uid(3), showSourceKey="1:s",
                      mapVersionClientId=uid(6), mapRequest=dict(sections=[self.section]))
        self.bundle = dict(schemaVersion=1, datasetId="demo", inputSha256=digest, source="ticketbox.vn",
                           asOf="2026-12-14T00:00:00Z", target=target, events=[self.event], showMaps=[layout],
                           organizations=[dict(organizerKey="org", externalKey=uid(7))],
                           venues=[dict(venueClientId=uid(1), targetOrganizerKey="org", name="Hall", addressDetail="A")],
                           assets=[dict(assetKey=key, sha256=digest, localPath="img")])

    def check(self, error=None):
        result = validate(self.bundle, self.policy, self.root)
        if error:
            self.assertFalse(result["valid"])
            self.assertIn(error, [e["code"] for e in result["errors"]])
            self.assertNotIn("expectedInventory", result)
        else:
            self.assertTrue(result["valid"], result["errors"])
        return result

    def test_schema(self):
        for name in ["policy", "bundle"]:
            Draft202012Validator.check_schema(read(HERE / f"{name}.schema.json"))

    def test_ga(self):
        report = self.check()
        self.assertFalse(report["inventoryVerified"])
        self.assertEqual(report["summary"]["expectedBuckets"], 1)
        self.assertIn("capacity_unverified", report["needsReview"][0]["reasons"])
        self.event["mapStatus"] = self.ticket["capacitySource"] = "Approved"
        self.assertEqual(self.check()["needsReview"], [])

    def test_missing_map_even_without_flag(self):
        self.bundle["showMaps"] = []
        self.check("offline_show_map_missing")

    def test_mapped_ga(self):
        self.ticket.update(salesMode="Mapped", seatMapSectionId=uid(5))
        self.assertEqual(self.check()["summary"]["expectedBuckets"], 1)
        self.section["gaCapacity"] = 2
        self.check("ticket_ga_capacity_mismatch")

    def test_seat(self):
        self.ticket.update(salesMode="Mapped", seatMapSectionId=uid(5), seatDefinitionIds=[uid(9)])
        seat = dict(id=uid(9), isActive=True, seatNumber=1, positionX=1, positionY=2)
        self.section.update(type=1, gaCapacity=None, rows=[dict(id=uid(8), rowLabel="A", seatCount=1, seats=[seat])])
        summary = self.check()["summary"]
        self.assertEqual((summary["expectedBuckets"], summary["expectedUnits"]), (0, 1))
        seat["isActive"] = False
        self.check("ticket_seat_capacity_mismatch")

    def test_proposal(self):
        self.event["mapStatus"] = "Proposal"
        self.check("proposal_requires_draft")
        self.event["draftOnly"] = True
        self.ticket["salesMode"] = "Unconfigured"
        self.bundle["showMaps"] = []
        self.assertEqual(self.check()["expectedInventory"], [])

    def test_policy(self):
        self.policy["exchangeRateVndPerUsd"] = 250000
        self.check("exchange_rate_mismatch")
        self.policy["requireInventoryVerification"] = False
        self.check("policy_schema")

    def test_price(self):
        self.ticket["price"] = "0.40"
        self.check("price_mismatch")

    def test_asset(self):
        self.bundle["assets"][0]["localPath"] = "../img"
        self.check("local_asset_path_invalid")

    def test_partial(self):
        self.event["sourceTicketDetailsComplete"] = False
        self.check("bundle_schema")

    def test_duplicate(self):
        self.bundle["events"].append(self.event)
        self.check("reused_entity_id")
