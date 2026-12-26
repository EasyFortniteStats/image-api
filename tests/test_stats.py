"""Run against the image API with uv run --no-project tests/test_stats.py."""

import json
import os
import struct
import unittest
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection


class StatsTests(unittest.TestCase):
    def render(
        self, mode: str = "Normal", *, status: int = 200, **fields: object
    ) -> bytes:
        entry = {
            "matchesPlayed": "266,209",
            "wins": "100,513",
            "winRatio": "37.76",
            "kills": "1,537,882",
            "kd": "4,743.75",
        }
        body: dict[str, object] = {
            "playerName": "ᵀᵀⱽ Štørm狐ツ 乂FN♛",
            "isVerified": True,
            "userName": "w" * 32,
            "inputTypes": ["keyboardmouse", "gamepad", "touch"],
            "timeWindow": "season",
            "seasonLabel": "Ch. 6 Season 4",
            "battlePassLevel": 1000.68,
            "battlePassLevelBarColors": [],
            "playtime": {"days": "1234", "hours": "23", "minutes": "59"},
            "overall": entry,
            "solo": {**entry, "top25": "109,231"},
            "duos": {**entry, "top12": "109,231"},
            "trios": {**entry, "top6": "109,231"},
            "squads": {**entry, "top6": "109,231"},
            "teams": entry if mode == "Normal" else None,
            **fields,
        }
        conn = HTTPConnection(
            "127.0.0.1", int(os.getenv("STATS_PORT", "5284")), timeout=10
        )
        try:
            headers = {"Content-Type": "application/json"}
            if key := os.getenv("API_KEY"):
                headers["Authorization"] = key
            conn.request("POST", f"/stats?type={mode}", json.dumps(body), headers)
            response = conn.getresponse()
            png = response.read()
            self.assertEqual(response.status, status, png[:256])
            if status == 200:
                self.assertEqual(response.getheader("Content-Type"), "image/png")
                self.assertEqual(png[:8], b"\x89PNG\r\n\x1a\n")
                self.assertEqual(
                    struct.unpack_from(">II", png, 16),
                    (1505, 964 if mode == "Normal" else 792),
                )
            return png
        finally:
            conn.close()

    def test_name_shaping_and_fallback(self) -> None:
        for first, second in (
            ("♛", "♞"),
            ("א", "ב"),
            ("狐", "猫"),
            ("W" * 16, "W" * 15 + "M"),
        ):
            with self.subTest(first=first):
                self.assertNotEqual(
                    self.render(playerName=first), self.render(playerName=second)
                )
        self.assertEqual(
            self.render(playerName="é" * 16),
            self.render(playerName="e\u0301" * 16),
        )

    def test_long_identity_keeps_window_and_inputs(self) -> None:
        def render(**fields: object) -> bytes:
            return self.render(
                "Competitive",
                status=200,
                playerName="صقر الصحراء ツ ١٢",
                competitive={},
                **fields,
            )

        png = render()
        self.assertNotEqual(png, render(timeWindow="lifetime"))
        self.assertNotEqual(png, render(inputTypes=["touch"]))
        self.assertNotEqual(png, render(seasonLabel="Ch. 6 Season 5"))

    def test_old_bot_payload_renders_the_same_single_rank_and_input(self) -> None:
        rank = {
            "currentDivision": 21,
            "currentDivisionName": "Unreal",
            "highestDivision": 21,
            "highestDivisionName": "Unreal",
            "ranking": "#1,234,567",
        }
        totals = {"earnings": "$7,123,456", "powerRanking": "1,234,567"}
        old = self.render(
            "Competitive",
            inputTypes=None,
            inputType="gamepad",
            competitive={
                **totals,
                "rankedStatsEntries": [{**rank, "rankingType": i} for i in (0, 1)],
            },
        )
        new = self.render(
            "Competitive",
            inputTypes=["gamepad"],
            competitive={
                "earnings": totals["earnings"],
                "trackerPowerRanking": totals["powerRanking"],
                "rank": rank,
            },
        )
        self.assertEqual(old, new)
        self.assertNotEqual(
            new, self.render("Competitive", inputTypes=["gamepad"], competitive=totals)
        )

    def test_zero_and_unavailable_are_distinct(self) -> None:
        empty = self.render("Competitive", competitive={})
        for key in ("earnings", "epicPowerRanking", "trackerPowerRanking"):
            self.assertNotEqual(
                empty, self.render("Competitive", competitive={key: "0"})
            )

    def test_invalid_requests(self) -> None:
        for inputs in ([], ["touch", "touch"], ["global", "gamepad"], ["unknown"]):
            self.render(status=400, inputTypes=inputs)
        self.render(status=400, backgroundImagePath="../outside.png")
        self.render(status=400, timeWindow="unknown")
        self.render(status=400, teams=None)
        self.render("Competitive", status=400)

    def test_unavailable_background_uses_default(self) -> None:
        self.assertEqual(self.render(), self.render(backgroundImagePath="missing.png"))

    @unittest.skipUnless(os.getenv("STATS_BACKGROUND"), "No custom artwork configured")
    def test_custom_panels_do_not_affect_later_renders(self) -> None:
        for mode in ("Normal", "Competitive"):
            with self.subTest(mode=mode):
                plain = self.render(mode, competitive={})
                custom = self.render(
                    mode,
                    competitive={},
                    backgroundImagePath=os.environ["STATS_BACKGROUND"],
                )
                self.assertNotEqual(plain, custom)
                self.assertEqual(self.render(mode, competitive={}), plain)

    def test_concurrent_requests_keep_player_data_separate(self) -> None:
        def render(name: str) -> bytes:
            return self.render(playerName=name)

        names = ["Skyline", "صقر", "狐ツ", "W" * 16]
        expected = list(map(render, names))
        with ThreadPoolExecutor(max_workers=4) as pool:
            self.assertEqual(list(pool.map(render, names * 2)), expected * 2)


if __name__ == "__main__":
    unittest.main()
