using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// The irl24 cars have the Indy V6 and nobody else does: the field from outside, the player from the driving seat.
public class SeriesEngineSoundTests
{
    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GameObject _car;

    static Type Runtime(string name) => Type.GetType(name + ", Assembly-CSharp", true);
    static object Get(object o, string field) => o.GetType().GetField(field, Any).GetValue(o);
    static float F(object o, string field) => (float)Get(o, field);
    static object Set(string side, string carset) => Runtime("SeriesEngineSound").GetMethod(side, Any).Invoke(null, new object[] { carset });

    [TearDown]
    public void PutBack() { if (_car != null) UnityEngine.Object.DestroyImmediate(_car); }

    [Test]
    public void OnlyTheIndyCarsHaveAnEngineOfTheirOwn()
    {
        foreach (string side in new[] { "Onboard", "Trackside" })
        {
            Assert.IsNotNull(Set(side, "irl24") as UnityEngine.Object, side);
            foreach (string other in new[] { "cup26", "xfi25", "cts25", "irl23", "", null })
                Assert.IsNull(Set(side, other), $"{side} {other}");
        }
    }

    [TestCase("irl24livery2", "IndyEngine_Onboard")]
    [TestCase("cup26livery89", "EngineSoundSet_Onboard")]
    public void ThePlayersEngineGoesWithThePaint(string livery, string expected)
    {
        var paint = Resources.Load<Sprite>(livery);
        Assert.IsNotNull(paint, livery);
        _car = new GameObject("PlayerCar");
        _car.AddComponent<SpriteRenderer>().sprite = paint;
        var engine = _car.AddComponent(Runtime("EngineAudio"));
        // A car that has already woken: its layers were filled in from the Cup set.
        var cup = UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Audio/EngineSoundSet_Onboard.asset");
        var type = engine.GetType();
        type.GetField("soundSet").SetValue(engine, cup);
        type.GetField("layers").SetValue(engine, Get(cup, "onLayers"));

        Runtime("SeriesEngineSound").GetMethod("GiveToPlayer", Any).Invoke(null, new object[] { _car });

        var set = (UnityEngine.Object)Get(engine, "soundSet");
        Assert.AreEqual(expected, set.name);
        Assert.AreSame(Get(set, "onLayers"), Get(engine, "layers"), "the car went on playing the loops it woke up with");
    }

    // Two loops playing together must be the same engine at the same revs, so neither may be stretched as far as
    // EngineAudio's limits (0.6 to 1.7) allow: past them the note stops rising and the two drift apart.
    [Test]
    public void EveryLoopFollowsTheRevsAcrossTheRacingRange()
    {
        foreach (string side in new[] { "Onboard", "Trackside" })
        foreach (string bank in new[] { "onLayers", "offLayers" })
        {
            var set = Set(side, "irl24");
            var layers = (Array)Get(set, bank);
            float redline = F(set, "redlineRpm");
            for (int i = 0; i < layers.Length; i++)
            {
                object layer = layers.GetValue(i);
                Assert.IsNotNull(Get(layer, "clip") as UnityEngine.Object, $"{side} {bank} {i}");
                float from = Mathf.Max(4000f, i > 0 ? F(layers.GetValue(i - 1), "centerRpm") : 0f);
                float to = i < layers.Length - 1 ? F(layers.GetValue(i + 1), "centerRpm") : redline;
                if (to <= 4000f || i == 0) continue;
                Assert.GreaterOrEqual(from / F(layer, "recordedRpm"), 0.6f, $"{side} {bank} {i} at {from} rpm");
                Assert.LessOrEqual(to / F(layer, "recordedRpm"), 1.7f, $"{side} {bank} {i} at {to} rpm");
            }
        }
    }
}
