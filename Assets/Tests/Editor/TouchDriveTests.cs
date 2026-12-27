using System.Linq;
using System.Collections.Generic;
using Draftmaster.Controls;
using NUnit.Framework;

// The on-screen driving controls for a phone: where the steering wheel and pedals sit on real phone and
// tablet screens, and which finger is doing what. TouchDriveControls only reads the fingers and draws; the
// rules are TouchLayout / TouchDriveState, and they are all here.
public class TouchDriveTests
{
    // Landscape phones and tablets, from a small old handset to a 4:3 tablet.
    static readonly (float w, float h)[] Screens =
    {
        (800f, 360f), (854f, 480f), (1280f, 720f), (1920f, 1080f), (2400f, 1080f), (2960f, 1440f), (2048f, 1536f),
    };

    static TouchLayout Layout(float w, float h) =>
        new TouchLayout(new TouchRect(0f, 0f, w, h), TouchLayout.UnitFor(w, h));

    static bool Inside(TouchRect inner, TouchRect outer) =>
        inner.x >= outer.x && inner.y >= outer.y && inner.xMax <= outer.xMax && inner.yMax <= outer.yMax;

    // ------------------------------------------------------------------ layout

    [Test]
    public void Unit_IsTheNearestHalfStep_FromTheShortSide()
    {
        Assert.AreEqual(1f, TouchLayout.UnitFor(800f, 360f));
        Assert.AreEqual(1.5f, TouchLayout.UnitFor(854f, 480f));
        Assert.AreEqual(2f, TouchLayout.UnitFor(1280f, 720f));
        Assert.AreEqual(3f, TouchLayout.UnitFor(2400f, 1080f));
        Assert.AreEqual(3.5f, TouchLayout.UnitFor(1920f, 1200f));
        Assert.AreEqual(2f, TouchLayout.UnitFor(1334f, 750f), "iPhone 6");
        Assert.AreEqual(3f, TouchLayout.UnitFor(2376f, 1060f), "Josh's phone");
        Assert.AreEqual(3f, TouchLayout.UnitFor(1080f, 2400f), "portrait takes the same unit as landscape");
        Assert.AreEqual(1f, TouchLayout.UnitFor(320f, 200f), "never below one pixel");
    }

    [Test]
    public void OnEveryScreen_NothingOverlaps_AndEverythingIsOnScreen()
    {
        foreach (var (w, h) in Screens)
        {
            var l = Layout(w, h);
            string at = $"{w}x{h}";

            Assert.IsTrue(Inside(l.throttle, l.safe), $"{at}: throttle {l.throttle} runs off the screen");
            Assert.IsTrue(Inside(l.brake, l.safe), $"{at}: brake {l.brake} runs off the screen");
            Assert.IsTrue(Inside(l.pause, l.safe), $"{at}: pause {l.pause} runs off the screen");
            Assert.IsTrue(Inside(l.wheel, l.safe), $"{at}: steering wheel {l.wheel} runs off the screen");
            Assert.AreEqual(l.wheel.width, l.wheel.height, 0.01f, $"{at}: the wheel isn't round");
            Assert.AreEqual(l.safe.yMax - TouchLayout.Margin * l.unit, l.wheel.yMax, 0.01f,
                            $"{at}: the wheel doesn't stand on the bottom margin like the pedals");
            Assert.IsFalse(l.wheel.Overlaps(l.brakeHit) || l.wheel.Overlaps(l.throttleHit), $"{at}: the wheel sits on a pedal");

            Assert.IsFalse(l.brake.Overlaps(l.throttle), $"{at}: the pedals overlap");
            Assert.IsFalse(l.brakeHit.Overlaps(l.throttleHit), $"{at}: one thumb could press both pedals");
            Assert.IsTrue(Inside(l.brake, l.brakeHit), $"{at}: part of the drawn brake doesn't press it");
            Assert.IsTrue(Inside(l.throttle, l.throttleHit), $"{at}: part of the drawn throttle doesn't press it");

            Assert.IsFalse(l.steerZone.Overlaps(l.brakeHit), $"{at}: steering zone reaches the brake");
            Assert.IsFalse(l.steerZone.Overlaps(l.throttleHit), $"{at}: steering zone reaches the throttle");
            Assert.IsFalse(l.pause.Inflate(TouchLayout.Slop * l.unit).Overlaps(l.steerZone),
                           $"{at}: a tap on pause could take the wheel");
            Assert.IsFalse(l.pause.Overlaps(l.brakeHit) || l.pause.Overlaps(l.throttleHit),
                           $"{at}: pause sits on a pedal");

            // Where the wheel is drawn is where a thumb has to land to steer.
            Assert.IsTrue(Inside(l.wheel, l.steerZone), $"{at}: the wheel {l.wheel} isn't in the steering zone {l.steerZone}");

            // The top of the screen is the HUD's (position, speed, lap): not a place a steer can start.
            Assert.GreaterOrEqual(l.steerZone.y, h * 0.2f, $"{at}: steering zone reaches up into the HUD");
        }
    }

    [Test]
    public void Pedals_AreBigEnoughForAThumb_AndStayInTheBottomHalf()
    {
        foreach (var (w, h) in Screens)
        {
            var l = Layout(w, h);
            // A landscape phone is ~65 mm tall and a thumb pad a good 8 mm across: a pedal under a sixth of the
            // height is a stab in the dark.
            Assert.GreaterOrEqual(l.throttle.height, h / 6f, $"{w}x{h}: throttle is too short");
            Assert.GreaterOrEqual(l.throttle.width, h / 8f, $"{w}x{h}: throttle is too narrow");

            // The race HUD's tyre/draft plate sits on the right a quarter to half way down; the pedals (and the
            // headset button that stands on them) stay below it.
            Assert.GreaterOrEqual(l.throttleHit.y, h * 0.45f, $"{w}x{h}: pedals reach up into the right-hand HUD");
        }
    }

    // A notch or camera cut-out on either end of a landscape phone takes a strip off the safe area.
    [Test]
    public void Notch_KeepsEveryControlInsideTheSafeArea()
    {
        var safe = new TouchRect(110f, 0f, 2400f - 220f, 1080f - 40f);
        var l = new TouchLayout(safe, TouchLayout.UnitFor(2400f, 1080f));

        Assert.IsTrue(Inside(l.throttle, safe), $"throttle {l.throttle} is under the notch");
        Assert.IsTrue(Inside(l.brake, safe), $"brake {l.brake} is under the notch");
        Assert.IsTrue(Inside(l.wheel, safe), $"steering wheel {l.wheel} is under the notch");
        Assert.GreaterOrEqual(l.steerZone.x, safe.x);
        Assert.AreEqual(safe.centerX, l.pause.centerX, 0.01f);
    }

    // ------------------------------------------------------------------ fingers

    static readonly TouchLayout L = Layout(1920f, 1080f);

    static List<TouchPoint> Fingers(params TouchPoint[] p) => new List<TouchPoint>(p);
    static TouchPoint F(int id, float x, float y) => new TouchPoint(id, x, y);

    // A point on the wheel's rim, `deg` clockwise from straight up: where a thumb turning it sits.
    static TouchPoint At(int id, float deg)
    {
        float rim = L.wheel.width * 0.4f;
        double r = deg * System.Math.PI / 180.0;
        return F(id, L.wheel.centerX + rim * (float)System.Math.Sin(r), L.wheel.centerY - rim * (float)System.Math.Cos(r));
    }

    // The top of the rim, where a thumb takes the wheel straight.
    static float SteerX => At(0, 0f).x;
    static float SteerY => At(0, 0f).y;

    [Test]
    public void Steering_TurnsTheWheelAboutItsHub_45DegreesIsFullLock()
    {
        var s = new TouchDriveState();

        s.Update(Fingers(At(1, 0f)), L);
        Assert.IsTrue(s.Steering);
        Assert.AreEqual(0f, s.Steer, "the wheel is straight until it is turned");

        s.Update(Fingers(At(1, 22.5f)), L);
        Assert.AreEqual(0.5f, s.Steer, 1e-3f, "clockwise is right");
        Assert.AreEqual(22.5f, s.WheelAngle, 0.05f);

        s.Update(Fingers(At(1, -45f)), L);
        Assert.AreEqual(-1f, s.Steer, 1e-3f, "45 degrees anticlockwise is full left");

        s.Update(Fingers(At(1, -90f)), L);
        Assert.AreEqual(-1f, s.Steer, 1e-3f, "past 45 is still full lock");
        Assert.AreEqual(-45f, s.WheelAngle, 0.05f, "the wheel stops at 45");

        s.Update(Fingers(At(1, -60f)), L);
        Assert.AreEqual(-1f, s.Steer, 1e-3f, "coming back from past the stop holds full lock until inside it");

        s.Update(Fingers(At(1, -22.5f)), L);
        Assert.AreEqual(-0.5f, s.Steer, 1e-3f);
    }

    [Test]
    public void Steering_TurnsFromWhereTheThumbLanded()
    {
        var s = new TouchDriveState();

        // Landing on the side of the rim doesn't snap the wheel round: it is taken where it is.
        s.Update(Fingers(At(1, -60f)), L);
        Assert.AreEqual(0f, s.Steer);

        s.Update(Fingers(At(1, -37.5f)), L);
        Assert.AreEqual(0.5f, s.Steer, 1e-3f);

        s.Update(Fingers(), L);
        Assert.AreEqual(0f, s.Steer, "let go, the wheel centres");

        s.Update(Fingers(At(2, 30f)), L);
        Assert.AreEqual(0f, s.Steer, "a fresh thumb takes it straight");
    }

    [Test]
    public void Steering_AThumbOnTheHubHoldsTheLock_AndCirclingKeepsCounting()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(At(1, 0f)), L);
        s.Update(Fingers(At(1, 22.5f)), L);
        s.Update(Fingers(F(1, L.wheel.centerX + 1f, L.wheel.centerY)), L);
        Assert.AreEqual(0.5f, s.Steer, 1e-3f, "on the hub the angle means nothing; the lock holds");

        // Round past the bottom of the hub: still more to the right, not a flip to full left.
        var t = new TouchDriveState();
        for (float a = 0f; a <= 200f; a += 20f) t.Update(Fingers(At(1, a)), L);
        Assert.AreEqual(1f, t.Steer, 1e-3f);
    }

    [Test]
    public void OnlyOneThumbSteers()
    {
        var s = new TouchDriveState();

        s.Update(Fingers(At(1, 0f)), L);
        s.Update(Fingers(At(1, 0f), At(2, 30f)), L);
        s.Update(Fingers(At(1, 0f), At(2, -30f)), L);
        Assert.AreEqual(0f, s.Steer, "a second thumb in the zone doesn't steer");

        s.Update(Fingers(At(1, 0f), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        Assert.AreEqual(0f, s.Throttle, "...nor press a pedal once it wanders over one");

        s.Update(Fingers(At(1, -11.25f), At(2, 40f)), L);
        Assert.AreEqual(-0.25f, s.Steer, 1e-3f);
    }

    [Test]
    public void SteeringThumb_StrayingOverThePedals_PressesNothing()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(F(1, SteerX, SteerY)), L);
        s.Update(Fingers(F(1, L.brake.centerX, L.brake.centerY)), L);
        Assert.AreEqual(0f, s.Brake);
        Assert.AreEqual(0f, s.Throttle);
        Assert.AreEqual(1f, s.Steer, "still steering, at full lock");
    }

    [Test]
    public void PedalThumb_SlidesFromBrakeToThrottle()
    {
        var s = new TouchDriveState();

        s.Update(Fingers(F(1, L.brake.centerX, L.brake.centerY)), L);
        Assert.AreEqual(1f, s.Brake);
        Assert.AreEqual(0f, s.Throttle);

        s.Update(Fingers(F(1, L.throttle.centerX, L.throttle.centerY)), L);
        Assert.AreEqual(0f, s.Brake);
        Assert.AreEqual(1f, s.Throttle);

        // Off the pedals altogether (up the right side of the screen): neither.
        s.Update(Fingers(F(1, L.throttle.centerX, L.throttle.y - L.unit * 40f)), L);
        Assert.AreEqual(0f, s.Brake);
        Assert.AreEqual(0f, s.Throttle);
        Assert.IsFalse(s.Steering);
    }

    [Test]
    public void AThumbAnywhereAcrossThePedals_PressesExactlyOne()
    {
        var s = new TouchDriveState();
        int id = 0;
        for (float x = L.brake.x; x < L.throttle.xMax; x += 1f)
        {
            s.Update(Fingers(F(++id, x, L.brake.centerY)), L);
            Assert.AreEqual(1f, s.Brake + s.Throttle, $"x = {x}: brake {s.Brake}, throttle {s.Throttle}");
        }
    }

    [Test]
    public void TwoPedalThumbs_PressBoth()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(F(1, L.brake.centerX, L.brake.centerY), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        Assert.AreEqual(1f, s.Brake);
        Assert.AreEqual(1f, s.Throttle);
    }

    [Test]
    public void DrivingWithBothThumbs()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(At(1, 0f), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        s.Update(Fingers(At(1, 45f), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        Assert.AreEqual(1f, s.Steer, 1e-4f);
        Assert.AreEqual(1f, s.Throttle);
        Assert.AreEqual(0f, s.Brake);
    }

    [Test]
    public void PauseTap_FiresOncePerLanding()
    {
        var s = new TouchDriveState();
        var p = F(1, L.pause.centerX, L.pause.centerY);

        s.Update(Fingers(p), L);
        Assert.IsTrue(s.PauseTapped);
        s.Update(Fingers(p), L);
        Assert.IsFalse(s.PauseTapped, "a held finger is one tap");
        s.Update(Fingers(), L);
        s.Update(Fingers(F(2, L.pause.centerX, L.pause.centerY)), L);
        Assert.IsTrue(s.PauseTapped);
        Assert.IsFalse(s.Steering);
        Assert.AreEqual(0f, s.Throttle + s.Brake);
    }

    // A one-off race has no driver on foot: towed in, the car's controls are off and pause is the only way out.
    [Test]
    public void ACarWithItsControlsOff_KeepsThePauseButton_WhenNobodyCanGetOut()
    {
        Assert.AreEqual(TouchDriveShow.PauseOnly, TouchDriveRules.Show(inSeat: true, carToDrive: false, noBody: true));
        Assert.AreEqual(TouchDriveShow.Nothing, TouchDriveRules.Show(inSeat: true, carToDrive: false, noBody: false));
        Assert.AreEqual(TouchDriveShow.Controls, TouchDriveRules.Show(inSeat: true, carToDrive: true, noBody: true));
        Assert.AreEqual(TouchDriveShow.Nothing, TouchDriveRules.Show(inSeat: false, carToDrive: true, noBody: true));
    }

    [Test]
    public void PauseAlone_TakesATapOnPause_AndNothingElse()
    {
        var s = new TouchDriveState { ButtonsOnly = true };
        var gas = F(1, L.throttle.centerX, L.throttle.centerY);
        s.Update(Fingers(gas, F(2, L.broadcast.centerX, L.broadcast.centerY)), L);
        Assert.AreEqual(0f, s.Throttle);
        Assert.IsFalse(s.BroadcastTapped);
        s.Update(Fingers(gas, F(3, L.pause.centerX, L.pause.centerY)), L);
        Assert.IsTrue(s.PauseTapped);

        // The car is handed back with a thumb already waiting on the gas.
        s.Reset();
        s.ButtonsOnly = false;
        s.Update(Fingers(gas), L);
        Assert.AreEqual(1f, s.Throttle);
    }

    [Test]
    public void LiftingEveryFinger_LetsGoOfEverything()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(F(1, SteerX, SteerY), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        s.Update(Fingers(At(1, 45f), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        s.Update(Fingers(), L);
        Assert.IsFalse(s.Steering);
        Assert.AreEqual(0f, s.Steer);
        Assert.AreEqual(0f, s.Throttle);
        Assert.AreEqual(0f, s.Brake);
    }

    // At 30 fps a quick re-grip lifts one thumb and plants the next inside a single frame.
    [Test]
    public void AThumbReplantedInOneFrame_TakesTheWheel()
    {
        var s = new TouchDriveState();
        s.Update(Fingers(At(1, 0f)), L);
        s.Update(Fingers(At(1, 30f)), L);
        s.Update(Fingers(At(2, 10f)), L);
        Assert.IsTrue(s.Steering);
        Assert.AreEqual(0f, s.Steer, "the new thumb takes the wheel where it lands");
        s.Update(Fingers(At(2, 32.5f)), L);
        Assert.AreEqual(0.5f, s.Steer, 1e-3f);
    }

    // The pause menu puts the controls away; when it closes, the fingers still down are placed again.
    [Test]
    public void AfterAReset_HeldThumbsCarryOn_ButTheHeldPauseFingerDoesNotTapAgain()
    {
        var s = new TouchDriveState();
        var wheel = F(1, SteerX, SteerY);
        var gas = F(2, L.throttle.centerX, L.throttle.centerY);
        var pause = F(3, L.pause.centerX, L.pause.centerY);

        s.Update(Fingers(wheel, gas, pause), L);
        Assert.IsTrue(s.PauseTapped);

        s.Reset();
        Assert.IsFalse(s.Steering);
        Assert.AreEqual(0f, s.Throttle);

        s.Update(Fingers(At(1, 22.5f), gas, pause), L);
        Assert.IsFalse(s.PauseTapped, "the finger that opened the menu is not a second tap");
        Assert.IsTrue(s.Steering);
        Assert.AreEqual(0f, s.Steer, "the wheel is taken from where the thumb is now");
        Assert.AreEqual(1f, s.Throttle);

        var wheelMoved = At(1, 45f);
        s.Update(Fingers(wheelMoved, gas, pause), L);
        Assert.AreEqual(0.5f, s.Steer, 1e-3f);

        s.Update(Fingers(wheelMoved, gas), L);
        s.Update(Fingers(wheelMoved, gas, F(4, L.pause.centerX, L.pause.centerY)), L);
        Assert.IsTrue(s.PauseTapped, "a fresh tap still pauses");
    }

    // ------------------------------------------------------------------ button steering

    [Test]
    public void SteerButtons_OnEveryScreen_AreOnScreen_InTheZone_AndApart()
    {
        foreach (var (w, h) in Screens)
        {
            var l = Layout(w, h);
            string at = $"{w}x{h}";
            Assert.IsTrue(Inside(l.steerLeft, l.safe), $"{at}: left button {l.steerLeft} runs off the screen");
            Assert.IsTrue(Inside(l.steerRight, l.safe), $"{at}: right button {l.steerRight} runs off the screen");
            Assert.IsTrue(Inside(l.steerLeftHit, l.steerZone), $"{at}: left button reaches outside the steering zone");
            Assert.IsTrue(Inside(l.steerRightHit, l.steerZone), $"{at}: right button reaches outside the steering zone");
            Assert.IsTrue(Inside(l.steerLeft, l.steerLeftHit), $"{at}: part of the drawn left button doesn't press it");
            Assert.IsTrue(Inside(l.steerRight, l.steerRightHit), $"{at}: part of the drawn right button doesn't press it");
            Assert.IsFalse(l.steerLeftHit.Overlaps(l.steerRightHit), $"{at}: one thumb could press both steer buttons");
        }
    }

    [Test]
    public void SteerButtons_PressFullLock_SlideAcross_AndCancelTogether()
    {
        var s = new TouchDriveState { SteerMode = TouchSteerMode.Buttons };

        s.Update(Fingers(F(1, L.steerLeft.centerX, L.steerLeft.centerY)), L);
        Assert.AreEqual(-1f, s.Steer);
        Assert.IsTrue(s.SteerLeftHeld);

        s.Update(Fingers(F(1, L.steerRight.centerX, L.steerRight.centerY)), L);
        Assert.AreEqual(1f, s.Steer, "sliding the thumb across switches button");

        s.Update(Fingers(F(1, L.steerRight.centerX, L.steerRight.centerY),
                         F(2, L.steerLeft.centerX, L.steerLeft.centerY)), L);
        Assert.AreEqual(0f, s.Steer, "both held cancel");

        s.Update(Fingers(), L);
        Assert.AreEqual(0f, s.Steer);
        Assert.IsFalse(s.SteerLeftHeld || s.SteerRightHeld);
    }

    [Test]
    public void SteerButtons_WithThePedals()
    {
        var s = new TouchDriveState { SteerMode = TouchSteerMode.Buttons };
        var gas = F(2, L.throttle.centerX, L.throttle.centerY);
        s.Update(Fingers(F(1, L.steerLeft.centerX, L.steerLeft.centerY), gas), L);
        Assert.AreEqual(-1f, s.Steer);
        Assert.AreEqual(1f, s.Throttle);

        // A steering thumb straying over the pedals presses nothing.
        s.Update(Fingers(F(1, L.brake.centerX, L.brake.centerY), gas), L);
        Assert.AreEqual(0f, s.Steer);
        Assert.AreEqual(0f, s.Brake);
    }

    // ------------------------------------------------------------------ Android's pad-button echoes

    [Test]
    public void PadKeyEcho_OnlyTheKeyPressJustAfterAPadPress_IsAnEcho()
    {
        var e = new PadKeyEcho();
        Assert.IsFalse(e.IsEcho(0.0), "no pad press yet: Esc is the phone's back gesture");
        Assert.IsFalse(e.IsEcho(5.0));

        e.PadPressed(10.0);
        Assert.IsTrue(e.IsEcho(10.0), "same timestamp — Android stamps the fallback with the button's time");
        Assert.IsTrue(e.IsEcho(10.05));
        Assert.IsTrue(e.IsEcho(10.0 + PadKeyEcho.Window));
        Assert.IsFalse(e.IsEcho(10.0 + PadKeyEcho.Window + 0.01), "a real key a moment later is a real key");
        Assert.IsFalse(e.IsEcho(9.9), "a key before the pad press isn't its echo");

        e.PadPressed(8.0);   // an older event arriving late doesn't wind the clock back
        Assert.IsTrue(e.IsEcho(10.1));

        e.Reset();
        Assert.IsFalse(e.IsEcho(10.1));
    }

    // ------------------------------------------------------------------ limiter and broadcast buttons

    [Test]
    public void TopButtons_OnEveryScreen_AreOnScreen_AndClearOfTheWheelAndPedals()
    {
        foreach (var (w, h) in Screens)
        {
            var l = Layout(w, h);
            string at = $"{w}x{h}";
            float slop = TouchLayout.Slop * l.unit;
            Assert.IsFalse(l.tv.Overlaps(l.broadcast), $"{at}: the TV sits on the Auto button");
            foreach (var (name, r) in new[] { ("limiter", l.limiter), ("broadcast", l.broadcast), ("tv", l.tv) })
            {
                Assert.IsTrue(Inside(r, l.safe), $"{at}: {name} {r} runs off the screen");
                Assert.IsFalse(r.Overlaps(l.pause), $"{at}: {name} sits on pause");
                Assert.IsFalse(r.Inflate(slop).Overlaps(l.steerZone), $"{at}: a tap on {name} could take the wheel");
                Assert.IsFalse(r.Overlaps(l.brakeHit) || r.Overlaps(l.throttleHit), $"{at}: {name} sits on a pedal");
            }
        }
    }

    // ------------------------------------------------------------------ upright rows (lane, buttons, teammates)

    [Test]
    public void UprightRows_OnEveryScreen_StackBottomLeft_OverTheSteering_ClearOfEverything()
    {
        foreach (var (lw, lh) in Screens)
        {
            float w = lh, h = lw;   // the same phones held upright
            var l = Layout(w, h);
            float slop = TouchLayout.Slop * l.unit, gap = TouchLayout.UprightGap * l.unit, p = TouchLayout.PauseSize * l.unit;
            foreach (var mode in new[] { TouchSteerMode.Buttons, TouchSteerMode.Wheel })
            foreach (var laneRow in new[] { true, false })
            {
                string at = $"{w}x{h} {mode} lane row {laneRow}";
                var lane = l.UprightLane(mode);
                var headset = l.UprightButton(mode, laneRow, TouchLayout.UprightHeadsetSlot);
                var tv = l.UprightButton(mode, laneRow, TouchLayout.UprightTvSlot);
                var team = l.UprightButton(mode, laneRow, TouchLayout.UprightTeamSlot);
                float steerTop = mode == TouchSteerMode.Buttons ? l.steerLeft.y : l.wheel.y;
                var steer = mode == TouchSteerMode.Buttons
                    ? new TouchRect(l.steerLeft.x, l.steerLeft.y, l.steerRight.xMax - l.steerLeft.x, l.steerLeft.height)
                    : l.wheel;

                // The lane spans the steering under it and stands a slop over it.
                Assert.AreEqual(steer.x, lane.x, 0.01f, $"{at}: the lane starts at the steering's left edge");
                Assert.AreEqual(steer.xMax, lane.xMax, 0.01f, $"{at}: the lane ends at the steering's right edge");
                Assert.AreEqual(steerTop - slop, lane.yMax, 0.01f, $"{at}: the lane stands a slop over the steering");

                // The buttons sit over the lane (or on the steering without it), left-aligned, in a row.
                float foot = laneRow ? lane.y - gap : steerTop - slop;
                Assert.AreEqual(foot, headset.yMax, 0.01f, $"{at}: the button row stands in the wrong place");
                Assert.AreEqual(steer.x, headset.x, 0.01f, $"{at}: the headset lines up with the steering's left edge");
                Assert.AreEqual(headset.y, tv.y, 0.01f, $"{at}: the TV sits level with the headset");
                Assert.AreEqual(headset.y, team.y, 0.01f, $"{at}: the teammates button sits level with the headset");
                float bgap = l.UprightButtonGap(mode), side = l.UprightButtonSize(mode);
                Assert.GreaterOrEqual(bgap, gap - 0.01f, $"{at}: the buttons crowd each other");
                Assert.Less(bgap, gap + l.unit * 1.5f, $"{at}: the buttons spread apart");
                Assert.AreEqual(side, headset.width, 0.01f, $"{at}: the headset is not the row's size");
                Assert.AreEqual(headset.height, headset.width, 0.01f, $"{at}: the headset is not square");
                Assert.Greater(side, p, $"{at}: the row buttons are no bigger than pause");
                Assert.AreEqual(0f, side / l.unit % 1f, 0.01f, $"{at}: the row buttons are off the design grid");
                Assert.AreEqual(headset.xMax + bgap, tv.x, 0.01f, $"{at}: the TV follows the headset");
                Assert.AreEqual(tv.xMax + bgap, team.x, 0.01f, $"{at}: the teammates button follows the TV");
                Assert.AreEqual(steer.xMax, team.xMax, 0.01f, $"{at}: the three buttons don't end at the steering's right edge");

                // The teammates open in the row over the buttons.
                float teamFoot = l.UprightTeammatesBottom(mode, laneRow);
                Assert.AreEqual(headset.y - gap, teamFoot, 0.01f, $"{at}: the teammates row stands in the wrong place");
                var mate = new TouchRect(steer.x, teamFoot - side, side, side);

                var pieces = new[] { ("headset", headset), ("tv", tv), ("teammates", team), ("teammate", mate) };
                foreach (var (name, r) in laneRow ? new[] { ("lane", lane) }.Concat(pieces) : pieces)
                {
                    Assert.IsTrue(Inside(r, l.safe), $"{at}: {name} {r} runs off the screen");
                    Assert.IsFalse(r.Overlaps(l.steerLeftHit) || r.Overlaps(l.steerRightHit), $"{at}: {name} sits on a steer button");
                    if (mode == TouchSteerMode.Wheel) Assert.IsFalse(r.Overlaps(l.wheel), $"{at}: {name} sits on the wheel");
                    Assert.IsFalse(r.Overlaps(l.brakeHit) || r.Overlaps(l.throttleHit), $"{at}: {name} sits on a pedal");
                    Assert.IsFalse(r.Overlaps(l.pause) || r.Overlaps(l.broadcast) || r.Overlaps(l.tv), $"{at}: {name} sits in the top row");
                    if (name != "teammate")
                        Assert.IsTrue(Inside(r, l.UprightRow(mode, laneRow, false)), $"{at}: a tap on {name} is outside the rows' band");
                    Assert.IsTrue(Inside(r, l.UprightRow(mode, laneRow, true)), $"{at}: open, a tap on {name} is outside the rows' band");
                }
                Assert.IsFalse(Inside(mate, l.UprightRow(mode, laneRow, false)), $"{at}: closed, the teammates row still holds the band");
            }
        }
    }

    [Test]
    public void UprightRows_ATapOnThem_DoesNotSteer()
    {
        var l = Layout(1080f, 2400f);
        foreach (var mode in new[] { TouchSteerMode.Buttons, TouchSteerMode.Wheel })
        {
            var s = new TouchDriveState { SteerMode = mode, UprightRowShown = true, UprightLaneRow = true, UprightTeammatesOpen = true };
            float b = l.UprightButtonSize(mode);
            var mate = new TouchRect(l.SteerLeft(mode), l.UprightTeammatesBottom(mode, true) - b, b, b);
            foreach (var (name, r) in new[] { ("lane", l.UprightLane(mode)), ("headset", l.UprightButton(mode, true, 0)), ("teammate", mate) })
            {
                s.Update(Fingers(F(1, r.centerX, r.centerY)), l);
                s.Update(Fingers(F(1, r.centerX + 40f, r.centerY)), l);   // and dragged
                Assert.AreEqual(0f, s.Steer, $"{mode}: a tap on the {name} steers");
                Assert.IsFalse(s.Steering, $"{mode}: a tap on the {name} took the wheel");
                s.Update(Fingers(), l);
            }

            // The steering under the rows still steers.
            var steer = mode == TouchSteerMode.Buttons ? l.steerLeft : l.wheel;
            s.Update(Fingers(F(2, steer.x + 4f, steer.centerY)), l);
            Assert.IsTrue(mode == TouchSteerMode.Buttons ? s.SteerLeftHeld : s.Steering, $"{mode}: the steering under the rows stopped answering");
            s.Update(Fingers(), l);
        }
    }

    // ------------------------------------------------------------------ landscape foot row (headset, TV, team cars)

    [Test]
    public void FootRow_RunsLeftFromTheRevCounter_AllOnOneLine_WhereThereIsRoom()
    {
        var row = new TouchFootRow(left: 800f, right: 1600f, foot: 1000f, gap: 18f);
        float right = 1600f;
        for (int i = 0; i < 4; i++)   // headset, TV, two team cars
        {
            var r = row.Next(96f, 96f);
            Assert.AreEqual(right, r.xMax, 0.01f, $"button {i} is not beside the last");
            Assert.AreEqual(1000f, r.yMax, 0.01f, $"button {i} is off the foot of the row");
            right = r.x - 18f;
        }
    }

    [Test]
    public void FootRow_ShortOfRoom_StartsAnotherRowOverTheFirst_NeverOverThePlate()
    {
        // Room for two of the three.
        var row = new TouchFootRow(left: 1390f, right: 1600f, foot: 1000f, gap: 18f);
        var headset = row.Next(96f, 96f);
        var tv = row.Next(96f, 96f);
        var team = row.Next(96f, 96f);
        Assert.AreEqual(headset.y, tv.y, 0.01f);
        Assert.GreaterOrEqual(tv.x, 1390f);
        Assert.AreEqual(headset.x, team.x, 0.01f, "the second row starts from the rev counter again");
        Assert.AreEqual(headset.y - 18f, team.yMax, 0.01f, "the second row stands one gap over the first");
    }

    [Test]
    public void FootRow_SaysWhenThereIsNoRoomForAButton()
    {
        Assert.IsTrue(new TouchFootRow(100f, 196f, 500f, 6f).Fits(96f));
        Assert.IsFalse(new TouchFootRow(100f, 190f, 500f, 6f).Fits(96f));
        Assert.IsFalse(new TouchFootRow(300f, 190f, 500f, 6f).Fits(96f));
    }

    [Test]
    public void FootButtons_ATapOnThem_DoesNotSteer()
    {
        foreach (var mode in new[] { TouchSteerMode.Buttons, TouchSteerMode.Wheel })
        {
            var s = new TouchDriveState { SteerMode = mode };
            var button = new TouchRect(L.steerZone.xMax - 120f, L.brake.yMax - 96f, 96f, 96f);
            s.FootButtons.Add(button);
            s.Update(Fingers(F(1, button.centerX, button.centerY)), L);
            s.Update(Fingers(F(1, button.centerX + 40f, button.y - 200f)), L);   // and dragged
            Assert.AreEqual(0f, s.Steer, $"{mode}: a tap on a foot button steers");
            Assert.IsFalse(s.Steering, $"{mode}: a tap on a foot button took the wheel");
            s.Update(Fingers(), L);

            var steer = mode == TouchSteerMode.Buttons ? L.steerLeft : L.wheel;
            s.Update(Fingers(F(2, steer.x + 4f, steer.centerY)), L);
            Assert.IsTrue(mode == TouchSteerMode.Buttons ? s.SteerLeftHeld : s.Steering, $"{mode}: the steering stopped answering");
        }
    }

    [Test]
    public void TopButtons_TakeATap_OnlyWhileShown()
    {
        var s = new TouchDriveState();
        var at = F(1, L.limiter.centerX, L.limiter.centerY);

        s.Update(Fingers(at), L);
        Assert.IsFalse(s.LimiterTapped, "a hidden limiter button takes no finger");
        s.Update(Fingers(), L);

        s.LimiterShown = true;
        s.Update(Fingers(F(2, L.limiter.centerX, L.limiter.centerY)), L);
        Assert.IsTrue(s.LimiterTapped);
        Assert.AreEqual(0f, s.Throttle + s.Brake, "a tap on the limiter presses no pedal");
        s.Update(Fingers(F(2, L.limiter.centerX, L.limiter.centerY)), L);
        Assert.IsFalse(s.LimiterTapped, "held is one tap, not one a frame");

        s.BroadcastShown = true;
        s.Update(Fingers(F(3, L.broadcast.centerX, L.broadcast.centerY)), L);
        Assert.IsTrue(s.BroadcastTapped);
    }

    [Test]
    public void PitButton_TakesTheLimitersPlace_OnlyWhileTheLimiterIsNot()
    {
        var s = new TouchDriveState();
        float x = L.limiter.centerX, y = L.limiter.centerY;

        s.Update(Fingers(F(1, x, y)), L);
        Assert.IsFalse(s.PitTapped, "a hidden PIT button takes no finger");
        s.Update(Fingers(), L);

        s.PitShown = true;
        s.Update(Fingers(F(2, x, y)), L);
        Assert.IsTrue(s.PitTapped, "PIT sits where LIMIT does");
        Assert.IsFalse(s.LimiterTapped);
        Assert.AreEqual(0f, s.Throttle + s.Brake, "a tap on PIT presses no pedal");
        s.Update(Fingers(F(2, x, y)), L);
        Assert.IsFalse(s.PitTapped, "held is one tap, not one a frame");
        s.Update(Fingers(), L);

        s.LimiterShown = true;   // on pit road the slot is the limiter's
        s.Update(Fingers(F(3, x, y)), L);
        Assert.IsTrue(s.LimiterTapped);
        Assert.IsFalse(s.PitTapped, "with LIMIT up, the slot is LIMIT's");
        s.Update(Fingers(), L);

        s.LimiterShown = false;
        s.ButtonsOnly = true;    // on Auto: the top row still answers
        s.Update(Fingers(F(4, x, y)), L);
        Assert.IsTrue(s.PitTapped, "on Auto, PIT still takes a tap");
    }

    [Test]
    public void ButtonsOnly_TheWheelAndPedalsTakeNoFinger()
    {
        var s = new TouchDriveState { ButtonsOnly = true, BroadcastShown = true };
        s.Update(Fingers(F(1, SteerX, SteerY), F(2, L.throttle.centerX, L.throttle.centerY)), L);
        Assert.AreEqual(0f, s.Steer);
        Assert.AreEqual(0f, s.Throttle);
        Assert.IsFalse(s.Steering);

        s.Update(Fingers(F(1, SteerX, SteerY), F(2, L.throttle.centerX, L.throttle.centerY),
                         F(3, L.broadcast.centerX, L.broadcast.centerY)), L);
        Assert.IsTrue(s.BroadcastTapped, "the Auto button still answers while the AI drives");
    }

    [Test]
    public void ButtonsOnly_TheSteerButtonsTakeNoFinger()
    {
        var s = new TouchDriveState { SteerMode = TouchSteerMode.Buttons, ButtonsOnly = true };
        s.Update(Fingers(F(1, L.steerLeft.centerX, L.steerLeft.centerY)), L);
        Assert.AreEqual(0f, s.Steer);
        Assert.IsFalse(s.SteerLeftHeld);
    }
}
