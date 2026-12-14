using Draftmaster.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// The built tracks read as straight down their long straights and as turns through their big corners, so the
// straight tow (Draftmaster.Sim.StraightDraft, read by DraftAero.StraightShareOn) lands where it should on the
// real geometry. The segments are read through SerializedObject: TrackInfoV2 lives in Assembly-CSharp, which an
// assembly definition cannot reference (see BuiltTrackAssetTests).
public class StraightDraftTrackTests
{
    [TestCase("FortWorth")]
    [TestCase("Charlotte")]
    [TestCase("WatkinsGlen")]
    public void LongStraightsDraftAsStraightsAndBigTurnsAsTurns(string id)
    {
        var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>($"Assets/Resources/Tracks/{id}.asset");
        Assert.IsNotNull(asset, id);
        var segments = new SerializedObject(asset).FindProperty("segments");
        int n = segments.arraySize;
        var lengths = new float[n];
        var angles = new float[n];
        var isTurn = new bool[n];
        float lap = 0f;
        for (int i = 0; i < n; i++)
        {
            var seg = segments.GetArrayElementAtIndex(i);
            lengths[i] = Mathf.Max(0f, seg.FindPropertyRelative("length").floatValue);
            isTurn[i] = seg.FindPropertyRelative("type").enumValueIndex == 1;   // TrackInfoV2.SegmentType.Turn
            float deg = Mathf.Abs(seg.FindPropertyRelative("angle").floatValue);
            angles[i] = isTurn[i] ? deg * Mathf.Deg2Rad : 0f;
            lap += lengths[i];
        }
        var cum = StraightDraft.CumulativeTurn(lengths, angles);

        int straights = 0, turns = 0;
        float start = 0f;
        for (int i = 0; i < n; i++)
        {
            float mid = start + lengths[i] * 0.5f;
            if (!isTurn[i] && lengths[i] >= 300f)
            {
                Assert.AreEqual(1f, StraightDraft.Share(lengths, cum, lap, mid), 1e-3f, id + " straight at " + start);
                straights++;
            }
            if (isTurn[i] && angles[i] >= 60f * Mathf.Deg2Rad)
            {
                Assert.AreEqual(0f, StraightDraft.Share(lengths, cum, lap, mid), 1e-3f, id + " turn at " + start);
                turns++;
            }
            start += lengths[i];
        }
        Assert.Greater(straights, 0, id + ": no long straight checked");
        Assert.Greater(turns, 0, id + ": no big turn checked");
    }
}
