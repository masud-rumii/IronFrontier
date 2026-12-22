using System.Collections;
using IronFrontier.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class FoundationInputRegressionTests : InputTestFixture
    {
        private Keyboard _keyboard;
        private Mouse _mouse;

        public override void Setup()
        {
            base.Setup();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
        }

        [UnityTest]
        public IEnumerator MouseDelta_MultipleEventsInOneUpdate_SumsWithoutDoubleCounting()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(reader, Is.Not.Null);
            // Disable orbit camera so we directly verify PlayerInputReader consumption.
            var cam = Object.FindAnyObjectByType<IronFrontier.Presentation.ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                cam.enabled = false;
            }

            reader.ConsumeLookDelta();

            // Queue two delta events separated by a button click inside the SAME input update
            // (prevents FastMouse.MergeForward from coalescing the two events):
            //   Event 1: delta=(10, 2), buttons=0
            //   Event 2: delta=(0, 0),  buttons=1 (left button down barrier)
            //   Event 3: delta=(15, 3), buttons=1
            // With naive += in Look.performed, InputSystem's cumulative DeltaControl fires
            // (10, 2) then (25, 5), which falsely sums to (35, 7) instead of (25, 5).
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(10f, 2f), buttons = 0 });
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = Vector2.zero, buttons = 1 });
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(15f, 3f), buttons = 1 });
            InputSystem.Update();

            Vector2 consumed1 = reader.ConsumeLookDelta();
            Assert.That(consumed1.x, Is.EqualTo(25f).Within(0.001f), "Look delta X must not double-count.");
            Assert.That(consumed1.y, Is.EqualTo(5f).Within(0.001f), "Look delta Y must not double-count.");

            // Next update with NO mouse events must produce zero (no repeat).
            InputSystem.Update();
            Vector2 consumed2 = reader.ConsumeLookDelta();
            Assert.That(consumed2, Is.EqualTo(Vector2.zero), "Consumed look delta must not repeat.");

            // Two consecutive updates BEFORE consuming should sum both updates cleanly.
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(4f, -1f) });
            InputSystem.Update();
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(6f, 3f) });
            InputSystem.Update();

            Vector2 consumedMulti = reader.ConsumeLookDelta();
            Assert.That(consumedMulti.x, Is.EqualTo(10f).Within(0.001f));
            Assert.That(consumedMulti.y, Is.EqualTo(2f).Within(0.001f));
            Assert.That(reader.ConsumeLookDelta(), Is.EqualTo(Vector2.zero));
        }

        [UnityTest]
        public IEnumerator ScrollWheel_MultipleEventsInOneUpdate_SumsWithoutDoubleCounting()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(reader, Is.Not.Null);
            var cam = Object.FindAnyObjectByType<IronFrontier.Presentation.ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                cam.enabled = false;
            }

            reader.ConsumeZoomDelta();

            // Queue two scroll events separated by a button event inside the SAME input update
            // (prevents FastMouse.MergeForward from coalescing them):
            //   Event 1: scroll=(0, 1.5), buttons=0
            //   Event 2: scroll=(0, 0),   buttons=1 (barrier)
            //   Event 3: scroll=(0, 2.5), buttons=1
            // With naive += in Zoom.performed, cumulative DeltaControl fires 1.5 then 4.0 -> 5.5.
            InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0f, 1.5f), buttons = 0 });
            InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = Vector2.zero, buttons = 1 });
            InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0f, 2.5f), buttons = 1 });
            InputSystem.Update();

            float zoom1 = reader.ConsumeZoomDelta();
            Assert.That(zoom1, Is.EqualTo(4.0f).Within(0.001f), "Scroll zoom must not double-count.");

            // Next update with NO scroll events must produce zero (no repeat).
            InputSystem.Update();
            Assert.That(reader.ConsumeZoomDelta(), Is.EqualTo(0f), "Consumed scroll delta must not repeat.");

            // Two consecutive updates BEFORE consuming should sum both updates cleanly.
            InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0f, -1f) });
            InputSystem.Update();
            InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0f, 3f) });
            InputSystem.Update();

            Assert.That(reader.ConsumeZoomDelta(), Is.EqualTo(2f).Within(0.001f));
            Assert.That(reader.ConsumeZoomDelta(), Is.EqualTo(0f));
        }

        [UnityTest]
        public IEnumerator Reader_DisableAndReenable_ReportsInactiveAndCleansSubscriptions()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(reader, Is.Not.Null);
            var cam = Object.FindAnyObjectByType<IronFrontier.Presentation.ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                cam.enabled = false;
            }

            Assert.That(reader.IsInputActive, Is.True);

            Press(_keyboard.wKey);
            InputSystem.Update();
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));

            // Disable -> IsInputActive must be false and all input cleared.
            reader.enabled = false;
            yield return null;

            Assert.That(reader.IsInputActive, Is.False, "IsInputActive must be false while disabled.");
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Assert.That(reader.PendingLookDelta, Is.EqualTo(Vector2.zero));
            Assert.That(reader.PendingZoomDelta, Is.EqualTo(0f));

            // Events while disabled must not be accumulated.
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(20f, 10f), scroll = new Vector2(0f, 2f) });
            InputSystem.Update();
            Assert.That(reader.ConsumeLookDelta(), Is.EqualTo(Vector2.zero));
            Assert.That(reader.ConsumeZoomDelta(), Is.EqualTo(0f));

            // Release, re-enable, and verify NO duplicate subscriptions (Escape toggles ONCE, Look reads exact delta).
            Release(_keyboard.wKey);
            reader.enabled = true;
            yield return null;
            Assert.That(reader.IsInputActive, Is.True);

            // Cycle disable/enable a second time to catch leaked subscriptions.
            reader.enabled = false;
            reader.enabled = true;
            yield return null;

            Press(_keyboard.escapeKey);
            InputSystem.Update();
            Assert.That(reader.IsPaused, Is.True, "Escape must toggle pause exactly once after re-enable.");
            Release(_keyboard.escapeKey);
            Press(_keyboard.escapeKey);
            InputSystem.Update();
            Assert.That(reader.IsPaused, Is.False, "Escape must resume cleanly after re-enable.");
            Release(_keyboard.escapeKey);

            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(7f, 3f) });
            InputSystem.Update();
            Vector2 lookAfterReenable = reader.ConsumeLookDelta();
            Assert.That(lookAfterReenable.x, Is.EqualTo(7f).Within(0.001f));
            Assert.That(lookAfterReenable.y, Is.EqualTo(3f).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator Reader_ConfigureAssetReplacement_ClearsStaleMovementAndDeltas()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(reader, Is.Not.Null);
            var cam = Object.FindAnyObjectByType<IronFrontier.Presentation.ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                cam.enabled = false;
            }

            // Build active held movement + transient look/zoom.
            Press(_keyboard.dKey);
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(12f, -4f), scroll = new Vector2(0f, 3f) });
            InputSystem.Update();
            Assert.That(reader.Move.x, Is.GreaterThan(0.5f));
            Assert.That(reader.PendingLookDelta.sqrMagnitude, Is.GreaterThan(0f));

            // Replace asset with null -> stale movement and deltas must clear immediately.
            reader.ConfigureAsset(null);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero), "Stale Move must clear on ConfigureAsset(null).");
            Assert.That(reader.PendingLookDelta, Is.EqualTo(Vector2.zero));
            Assert.That(reader.PendingZoomDelta, Is.EqualTo(0f));

            // Replace with a fresh runtime InputActionAsset matching the Foundation map.
            Release(_keyboard.dKey);
            InputActionAsset replacement = CreateMinimalReplacementAsset();
            try
            {
                reader.ConfigureAsset(replacement);
                InputSystem.Update();
                Assert.That(reader.Move, Is.EqualTo(Vector2.zero));

                Press(_keyboard.aKey);
                InputSystem.Update();
                Assert.That(reader.Move.x, Is.LessThan(-0.5f));
                Release(_keyboard.aKey);
                InputSystem.Update();
            }
            finally
            {
                Object.Destroy(replacement);
            }
        }

        private static InputActionAsset CreateMinimalReplacementAsset()
        {
            InputActionAsset asset = ScriptableObject.CreateInstance<InputActionAsset>();
            InputActionMap map = asset.AddActionMap("Foundation");
            InputAction move = map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            map.AddAction("Look", InputActionType.Value, "<Mouse>/delta", expectedControlLayout: "Vector2");
            map.AddAction("Zoom", InputActionType.Value, "<Mouse>/scroll/y", expectedControlLayout: "Axis");
            map.AddAction("Pause", InputActionType.Button, "<Keyboard>/escape");
            return asset;
        }

        [UnityTest]
        public IEnumerator Reader_ApplicationSuspensionAndResumption_ClearsInputIndependentlyOfFocus()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(reader, Is.Not.Null);
            var cam = Object.FindAnyObjectByType<IronFrontier.Presentation.ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                cam.enabled = false;
            }

            // Suspend while holding W -> input must deactivate and clear.
            Press(_keyboard.wKey);
            InputSystem.Update();
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));

            reader.SendMessage("OnApplicationPause", true);
            yield return null;
            Assert.That(reader.HasFocus, Is.False);
            Assert.That(reader.IsInputActive, Is.False);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));

            // Case 1: Resume while W is STILL held -> must stay stopped until released.
            reader.SendMessage("OnApplicationPause", false);
            yield return null;
            InputSystem.Update();
            Assert.That(reader.HasFocus, Is.True);
            Assert.That(reader.IsInputActive, Is.True);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero), "Held key across suspension must not move on resume.");

            // Release W, then press W -> moves normally again.
            Release(_keyboard.wKey);
            InputSystem.Update();
            Press(_keyboard.wKey);
            InputSystem.Update();
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));

            // Case 2: Suspend while holding W, release W during suspension, then resume -> next press moves immediately.
            reader.SendMessage("OnApplicationPause", true);
            Release(_keyboard.wKey);
            InputSystem.Update();
            reader.SendMessage("OnApplicationPause", false);
            yield return null;
            Press(_keyboard.wKey);
            InputSystem.Update();
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f), "Fresh key press after resume must move immediately.");

            Release(_keyboard.wKey);
            InputSystem.Update();
        }
    }
}
