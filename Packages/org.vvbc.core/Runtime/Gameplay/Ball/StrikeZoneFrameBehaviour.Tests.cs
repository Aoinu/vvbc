using Tsukimi;
using UnityEngine;

public partial class StrikeZoneFrameBehaviour
{
    [TsukimiTest]
    public void FramePointsFormClosedRectangleWithOffset()
    {
        Vector3 origin = new Vector3(1f, 0f, 2f);
        Vector3 forward = Vector3.forward;
        Vector2 offset = new Vector2(0.1f, 0.2f);
        Vector3 p0 = StrikeZoneGeometry.FramePoint(origin, forward, 0.4f, 0.5f, 1f, offset, 0);
        Vector3 p2 = StrikeZoneGeometry.FramePoint(origin, forward, 0.4f, 0.5f, 1f, offset, 2);
        Vector3 p4 = StrikeZoneGeometry.FramePoint(origin, forward, 0.4f, 0.5f, 1f, offset, 4);
        Assert.IsTrue((p0 - p4).sqrMagnitude < 0.0000001f);
        // Right of +Z is +X: centre x = 1 + 0.1, half width 0.2.
        Assert.IsTrue(Mathf.Abs(p0.x - 0.9f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(p0.y - 0.7f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(p2.x - 1.3f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(p2.y - 1.2f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(p2.z - 2f) < 0.00001f);
    }

    // The frame's corners are the corners of the rectangle pitches are judged in: same plane, sides,
    // height and rotation (docs/development/automatic-umpire.md, the judgment plane).
    [TsukimiTest]
    public void TheFrameIsTheRectanglePitchesAreJudgedIn()
    {
        Assert.AreEqual(0f, frontOffset, "the frame is drawn on the plate's front edge");
        Vector3 plate = new Vector3(3f, 0.2f, -7f);
        Vector3 forward = StrikeZoneGeometry.Forward(new Vector3(0.6f, 0f, 0.8f));
        Vector3 right = StrikeZoneGeometry.Right(forward);
        Vector2 offset = new Vector2(0.03f, -0.02f);
        const float depth = 0.4318f, width = 0.4318f, bottom = 0.5f, top = 1f;
        // As StrikeZoneBehaviour._Snapshot hands them to the judgment.
        Vector3 origin = plate + right * offset.x;
        float judgedBottom = bottom + offset.y, judgedTop = top + offset.y;
        Vector3 plane = plate + forward * (depth + frontOffset);
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = StrikeZoneGeometry.FramePoint(plane, forward, width, bottom, top, offset, i);
            Vector3 from = corner - origin;
            Assert.IsTrue(Mathf.Abs(Vector3.Dot(from, forward) - depth) < 0.00001f, "front and back");
            Assert.IsTrue(Mathf.Abs(Vector3.Dot(from, right) - (i >= 2 ? 0.5f : -0.5f) * width) < 0.00001f, "left and right");
            Assert.IsTrue(Mathf.Abs(from.y - (i == 1 || i == 2 ? judgedTop : judgedBottom)) < 0.00001f, "height");
            // A ball of no size on the corner touches; just outside it does not.
            Vector3 outward = right * (i >= 2 ? 0.001f : -0.001f) + Vector3.up * (i == 1 || i == 2 ? 0.001f : -0.001f);
            Assert.IsTrue(StrikeZoneGeometry.ContainsBall(corner - outward * 0.1f, 0f, origin, right, width, judgedBottom, judgedTop));
            Assert.IsFalse(StrikeZoneGeometry.ContainsBall(corner + outward, 0f, origin, right, width, judgedBottom, judgedTop));
        }
    }

    [TsukimiTest]
    public void TheBorderLiesOutsideTheLineWithoutCoveringIt()
    {
        // Line 5 mm: its outer edge is 2.5 mm out; the border's inner edge starts there.
        float middle = BorderOffset(0.005f, 0.004f);
        Assert.IsTrue(Mathf.Abs(middle - 0.002f - 0.0025f) < 0.000001f);
    }

    // The TIME cross (docs/development/batter-box-match.md): each bar, centred in the frame, ends in two corners.
    [TsukimiTest]
    public void TheDiagonalsEndInTheFramesCorners()
    {
        for (int i = 0; i < 3; i++)
        {
            float width = 0.4318f;
            float height = i == 0 ? 0.477f : i == 1 ? 0.33f : 0.6f;
            float angle = StrikeZoneGeometry.DiagonalAngle(width, height) * Mathf.Deg2Rad;
            float half = StrikeZoneGeometry.DiagonalLength(width, height) * 0.5f;
            Assert.IsTrue(Mathf.Abs(Mathf.Cos(angle) * half - width * 0.5f) < 0.00001f);
            Assert.IsTrue(Mathf.Abs(Mathf.Sin(angle) * half - height * 0.5f) < 0.00001f);
        }
    }
}
