using UnityEngine;

namespace IronFrontier.Presentation
{
    public enum TrainingStepId
    {
        Drive = 0,
        Camera = 1,
        Slopes = 2,
        Fire = 3,
        HitTarget = 4,
        Reset = 5,
        Complete = 6
    }

    /// <summary>
    /// Guided interactive proving-ground training sequence (PLAY-001).
    /// Read-only progression observer in PurbachalProvingGround — teaches Drive, Camera, Slopes,
    /// Aim/Fire, Hit Target, and Reset/Respawn with zero AI opponents and zero gameplay mutation.
    /// Hidden automatically during -ironfrontier-pg-route automated screenshot capture.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PurbachalTrainingSequence : MonoBehaviour
    {
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private CombatTrainingController combatController;

        private TrainingStepId _step = TrainingStepId.Drive;
        private Vector3 _startPos;
        private float _startCamYaw;
        private bool _initialized;
        private bool _hiddenForAutoRoute;
        private int _initialShots;
        private int _initialHits;
        private int _initialResets;

        public TrainingStepId CurrentStep => _step;
        public bool IsComplete => _step == TrainingStepId.Complete;

        public static string GetStepPrompt(TrainingStepId step)
        {
            switch (step)
            {
                case TrainingStepId.Drive: return "1/6 Drive: Hold W / S to move and A / D to steer";
                case TrainingStepId.Camera: return "2/6 Camera: Move mouse to aim, Shift for Gunner view, scroll to zoom";
                case TrainingStepId.Slopes: return "3/6 Terrain: Drive onto the western hills (PG-B) to feel suspension";
                case TrainingStepId.Fire: return "4/6 Fire: Press Left Click to fire the main gun";
                case TrainingStepId.HitTarget: return "5/6 Target: Hit a practice target in PG-E range";
                case TrainingStepId.Reset: return "6/6 Reset: Press F5 to reset & recover cleanly";
                default: return "Training Complete — Free roam Purbachal Proving Ground (O = Settings)";
            }
        }

        private void Awake()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-ironfrontier-pg-route") _hiddenForAutoRoute = true;
            }
            if (vehicleAdapter == null) vehicleAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            if (combatController == null) combatController = FindAnyObjectByType<CombatTrainingController>();
        }

        private void Start()
        {
            if (vehicleAdapter != null) _startPos = vehicleAdapter.transform.position;
            if (aimCamera != null) _startCamYaw = aimCamera.CameraYawDeg;
            if (combatController != null)
            {
                _initialShots = combatController.WeaponSim != null ? combatController.WeaponSim.ShotsFired : 0;
                _initialHits = combatController.TotalDamageDealt;
                _initialResets = combatController.TrainingResetCount;
            }
            _initialized = true;
        }

        private void Update()
        {
            if (!_initialized || _step == TrainingStepId.Complete) return;

            switch (_step)
            {
                case TrainingStepId.Drive:
                    if (vehicleAdapter != null && Vector3.Distance(vehicleAdapter.transform.position, _startPos) > 6.0f)
                        _step = TrainingStepId.Camera;
                    break;
                case TrainingStepId.Camera:
                    if (aimCamera != null &&
                        (Mathf.Abs(Mathf.DeltaAngle(aimCamera.CameraYawDeg, _startCamYaw)) > 20f ||
                         aimCamera.ViewMode == TrackedAimViewMode.Gunner))
                        _step = TrainingStepId.Slopes;
                    break;
                case TrainingStepId.Slopes:
                    if (vehicleAdapter != null && Mathf.Abs(vehicleAdapter.CurrentState.Vehicle.PitchDegrees) > 3.5f)
                        _step = TrainingStepId.Fire;
                    break;
                case TrainingStepId.Fire:
                    if (combatController != null && combatController.WeaponSim != null &&
                        combatController.WeaponSim.ShotsFired > _initialShots)
                        _step = TrainingStepId.HitTarget;
                    break;
                case TrainingStepId.HitTarget:
                    if (combatController != null && combatController.TotalDamageDealt > _initialHits)
                        _step = TrainingStepId.Reset;
                    break;
                case TrainingStepId.Reset:
                    if (combatController != null && combatController.TrainingResetCount > _initialResets)
                        _step = TrainingStepId.Complete;
                    break;
            }
        }

        private void OnGUI()
        {
            if (_hiddenForAutoRoute || !Application.isPlaying) return;
            var rect = new Rect(18f, 44f, 460f, 32f);
            GUI.color = new Color(0.05f, 0.07f, 0.09f, 0.72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = _step == TrainingStepId.Complete ? new Color(0.45f, 0.96f, 0.56f, 1f) : new Color(0.95f, 0.96f, 0.98f, 1f);
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 8, 0, 0) };
            GUI.Label(rect, GetStepPrompt(_step), style);
            GUI.color = Color.white;
        }
    }
}
