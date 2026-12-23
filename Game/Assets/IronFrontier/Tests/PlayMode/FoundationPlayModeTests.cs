using System.Collections;
using IronFrontier.Core;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class FoundationPlayModeTests : InputTestFixture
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
        public IEnumerator FoundationTest_MoveNormalizesDiagonalAndStopsOnRelease()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            PlaceholderTestTarget target = Object.FindAnyObjectByType<PlaceholderTestTarget>();
            Assert.That(reader, Is.Not.Null);
            Assert.That(target, Is.Not.Null);

            Vector3 startPos = target.transform.position;

            // Press W + D simultaneously -> diagonal must be normalized to magnitude 1.
            Press(_keyboard.wKey);
            Press(_keyboard.dKey);
            yield return null;
            yield return null;

            Assert.That(reader.Move.magnitude, Is.EqualTo(1f).Within(0.01f));
            Assert.That(target.transform.position.x, Is.GreaterThan(startPos.x + 0.001f));
            Assert.That(target.transform.position.z, Is.GreaterThan(startPos.z + 0.001f));

            // Release both keys -> held input must clear immediately and movement stops.
            Release(_keyboard.wKey);
            Release(_keyboard.dKey);
            yield return null;
            Vector3 stoppedPos = target.transform.position;
            yield return null;

            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Assert.That(Vector3.Distance(target.transform.position, stoppedPos), Is.LessThan(0.0001f));
        }

        [UnityTest]
        public IEnumerator FoundationTest_CameraOrbitsIndependentlyAndConsumesTransientDeltas()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            PlaceholderTestTarget target = Object.FindAnyObjectByType<PlaceholderTestTarget>();
            ThirdPersonOrbitCamera orbitCamera = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(reader, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            Assert.That(orbitCamera, Is.Not.Null);

            Vector3 targetStartPos = target.transform.position;
            Quaternion targetStartRot = target.transform.rotation;
            float startYaw = orbitCamera.YawDegrees;
            float startDistance = orbitCamera.Distance;

            // Queue mouse delta + scroll wheel event.
            Set(_mouse.delta, new Vector2(120f, -40f));
            Set(_mouse.scroll, new Vector2(0f, 2f));
            yield return null;
            // Clear mouse delta for next frame so only the queued delta applies.
            Set(_mouse.delta, Vector2.zero);
            Set(_mouse.scroll, Vector2.zero);
            yield return null;

            // Camera orbited and zoomed; transient deltas were consumed to zero.
            Assert.That(orbitCamera.YawDegrees, Is.Not.EqualTo(startYaw));
            Assert.That(orbitCamera.Distance, Is.LessThan(startDistance));
            Assert.That(reader.PendingLookDelta, Is.EqualTo(Vector2.zero));
            Assert.That(reader.PendingZoomDelta, Is.EqualTo(0f));

            // Placeholder tank itself must NOT have moved or rotated from camera orbit.
            Assert.That(target.transform.position, Is.EqualTo(targetStartPos));
            Assert.That(target.transform.rotation, Is.EqualTo(targetStartRot));
        }

        [UnityTest]
        public IEnumerator FoundationTest_PauseTogglesOncePerPressAndBlocksInputUntilResumed()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            PlaceholderTestTarget target = Object.FindAnyObjectByType<PlaceholderTestTarget>();
            ThirdPersonOrbitCamera orbitCamera = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();

            // Press and hold Escape across multiple frames -> toggles pause ONCE.
            Press(_keyboard.escapeKey);
            yield return null;
            yield return null;
            Assert.That(reader.IsPaused, Is.True);

            // While paused, movement and look/zoom must be blocked.
            Vector3 pausedTargetPos = target.transform.position;
            float pausedYaw = orbitCamera.YawDegrees;
            Press(_keyboard.wKey);
            Set(_mouse.delta, new Vector2(200f, 50f));
            Set(_mouse.scroll, new Vector2(0f, 5f));
            yield return null;
            Set(_mouse.delta, Vector2.zero);
            Set(_mouse.scroll, Vector2.zero);
            yield return null;

            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Assert.That(target.transform.position, Is.EqualTo(pausedTargetPos));
            Assert.That(orbitCamera.YawDegrees, Is.EqualTo(pausedYaw).Within(0.001f));

            // Release Escape and press again -> resumes cleanly.
            Release(_keyboard.escapeKey);
            yield return null;
            Press(_keyboard.escapeKey);
            yield return null;
            Release(_keyboard.escapeKey);
            Release(_keyboard.wKey);
            yield return null;

            Assert.That(reader.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator FoundationTest_FocusLossClearsInputAndPreventsStuckMovementOnReturn()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            PlaceholderTestTarget target = Object.FindAnyObjectByType<PlaceholderTestTarget>();

            Press(_keyboard.wKey);
            yield return null;
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));

            // Lose focus while W is still held.
            reader.SendMessage("OnApplicationFocus", false);
            yield return null;
            Assert.That(reader.HasFocus, Is.False);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Vector3 posAfterLoss = target.transform.position;

            // Regain focus while W is STILL physically held -> must NOT resume moving until released.
            reader.SendMessage("OnApplicationFocus", true);
            yield return null;
            yield return null;
            Assert.That(reader.HasFocus, Is.True);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Assert.That(Vector3.Distance(target.transform.position, posAfterLoss), Is.LessThan(0.0001f));

            // Release W and press again -> movement resumes cleanly.
            Release(_keyboard.wKey);
            yield return null;
            Press(_keyboard.wKey);
            yield return null;
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));
            Release(_keyboard.wKey);
            yield return null;
        }

        [UnityTest]
        public IEnumerator BootstrapScene_TransitionLoadsFoundationTestWithSingleCameraAndListener()
        {
            yield return SceneManager.LoadSceneAsync("Bootstrap", LoadSceneMode.Single);
            yield return null;

            BootstrapSceneTransition transition = Object.FindAnyObjectByType<BootstrapSceneTransition>();
            Assert.That(transition, Is.Not.Null);
            // Explicitly configure FoundationTest transition target (default standalone target is EnvironmentTest in v0.03).
            transition.SetTargetScene("FoundationTest", onlyOutsideEditor: true);
            Assert.That(transition.LoadTargetScene(), Is.True);
            yield return null;
            yield return null;

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("FoundationTest"));
            Assert.That(Object.FindObjectsByType<Camera>().Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsByType<AudioListener>().Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FoundationTest_HudPanelFullyContainsAllTextLinesAcrossStates()
        {
            yield return SceneManager.LoadSceneAsync("FoundationTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            MinimalStatusHud hud = Object.FindAnyObjectByType<MinimalStatusHud>();
            Assert.That(reader, Is.Not.Null);
            Assert.That(hud, Is.Not.Null);

            Transform panelTransform = hud.transform.Find("StatusPanel");
            Transform textTransform = panelTransform != null ? panelTransform.Find("StatusText") : null;
            Assert.That(panelTransform, Is.Not.Null);
            Assert.That(textTransform, Is.Not.Null);

            RectTransform panelRect = panelTransform.GetComponent<RectTransform>();
            VerticalLayoutGroup layoutGroup = panelTransform.GetComponent<VerticalLayoutGroup>();
            ContentSizeFitter sizeFitter = panelTransform.GetComponent<ContentSizeFitter>();
            Text statusText = textTransform.GetComponent<Text>();
            Assert.That(layoutGroup, Is.Not.Null);
            Assert.That(sizeFitter, Is.Not.Null);
            Assert.That(statusText, Is.Not.Null);

            // Active state
            AssertHudContainsText(panelRect, layoutGroup, statusText, "State: Input Active");

            // Paused state
            reader.SetPaused(true);
            yield return null;
            AssertHudContainsText(panelRect, layoutGroup, statusText, "State: Paused");

            // Unfocused state
            reader.SendMessage("OnApplicationFocus", false);
            yield return null;
            AssertHudContainsText(panelRect, layoutGroup, statusText, "State: Unfocused");
            reader.SendMessage("OnApplicationFocus", true);
            reader.SetPaused(false);
        }

        private static void AssertHudContainsText(
            RectTransform panelRect,
            VerticalLayoutGroup layoutGroup,
            Text statusText,
            string expectedStateLine)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);

            Assert.That(statusText.text, Does.Contain(expectedStateLine));
            Assert.That(statusText.text, Does.Contain("Escape: Pause/Resume"));

            float requiredWidth = statusText.preferredWidth + layoutGroup.padding.horizontal;
            float requiredHeight = statusText.preferredHeight + layoutGroup.padding.vertical;

            Assert.That(panelRect.rect.width, Is.GreaterThanOrEqualTo(requiredWidth - 0.5f),
                $"HUD panel width ({panelRect.rect.width}) must contain text + padding ({requiredWidth}).");
            Assert.That(panelRect.rect.height, Is.GreaterThanOrEqualTo(requiredHeight - 0.5f),
                $"HUD panel height ({panelRect.rect.height}) must contain text + padding ({requiredHeight}).");
        }
    }
}
