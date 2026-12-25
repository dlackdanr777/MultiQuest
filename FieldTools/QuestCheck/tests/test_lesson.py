import unittest
from test_collect import GOOD, KEY, c


class Lesson(unittest.TestCase):
    def test_active(self):
        raw = dict(GOOD, lessonActiveSinceMs=23, lastApp=dict(
            packageName="com.StoryWing.Solar_System", appOpen=True))
        result = c.project(raw, KEY)
        self.assertEqual(result["lessonSince"], 23)
        self.assertNotIn("deviceId", result)
        self.assertNotIn("lastApp", result)

    def test_missing_or_invalid(self):
        raw = dict(GOOD, lastApp=dict(packageName="com.StoryWing.SpaceApp", appOpen=True))
        for v in [None, False, -1, 5001]:
            self.assertNotIn("lesson", c.project(dict(raw, lessonActiveSinceMs=v), KEY))
        raw["lastApp"]["appOpen"] = False
        self.assertNotIn("lesson", c.project(dict(raw, lessonActiveSinceMs=2), KEY))
