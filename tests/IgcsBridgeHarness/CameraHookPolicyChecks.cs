// Checks when the camera hook has to move, and when it may be reported as healthy.
//
// CameraHookPolicy is linked in from the plugin's source, so this runs against the code
// that ships. Creating, enabling and disabling the hooks themselves needs the game, so the
// failure paths around those calls are left to code review and the in-game checks.

using CameraToolsXIV.Camera;

internal static class CameraHookPolicyChecks
{
    private const long T = 1_000_000;

    private const nint Lobby = 0x1000;
    private const nint World = 0x2000;
    private const nint Aiming = 0x3000;

    public static void Run(Action<string, bool, string?> check)
    {
        void Expect(
            string name, CameraHookStatus expected,
            nint active, nint hooked, bool failed, long moved, long detour)
        {
            var actual = CameraHookPolicy.Evaluate(active, hooked, failed, T, moved, detour);
            check(name, actual == expected, $"expected {expected}, got {actual}");
        }

        // --- Moving the hook ---------------------------------------------------------

        Expect("[AC-camera-hook-follow-1] lobby hook is not accepted for the world camera",
            CameraHookStatus.NeedsHook, World, Lobby, false, T - 5000, T - 10);
        Expect("[AC-camera-hook-follow-1] world hook is accepted for the world camera",
            CameraHookStatus.OnActiveCamera, World, World, false, T - 5000, T - 10);
        Expect("[AC-camera-hook-follow-2] first hook",
            CameraHookStatus.NeedsHook, World, 0, false, 0, 0);
        Expect("[AC-camera-hook-follow-3] a different Update asks for a move",
            CameraHookStatus.NeedsHook, Aiming, World, false, T - 5000, T - 10);

        // --- Wording -----------------------------------------------------------------

        void ExpectText(CameraHookStatus status, string expected)
        {
            var actual = CameraHookPolicy.Describe(status);
            check($"[AC-camera-hook-follow-4] {status} text", actual == expected, actual);
        }

        ExpectText(CameraHookStatus.OnActiveCamera, "Camera hook installed");
        ExpectText(CameraHookStatus.Waiting, "Waiting to hook the camera...");
        ExpectText(CameraHookStatus.NeedsHook, "Waiting to hook the camera...");
        ExpectText(CameraHookStatus.NotFiring, "Camera update not running");
        ExpectText(CameraHookStatus.Failed, "Camera hook failed -- add-ons cannot drive the camera");

        // --- Failures ----------------------------------------------------------------

        Expect("[AC-camera-hook-follow-5] a failed address reads as failed",
            CameraHookStatus.Failed, Lobby, 0, true, 0, 0);
        Expect("[AC-camera-hook-follow-5] a failure belongs to one address",
            CameraHookStatus.NeedsHook, World, 0, false, 0, 0);
        Expect("[EDGE-camera-hook-follow-5] a failed address is not retried",
            CameraHookStatus.Failed, Aiming, World, true, T - 5000, T - 10);
        Expect("[EDGE-camera-hook-follow-5] returning to the hooked camera reads as healthy",
            CameraHookStatus.OnActiveCamera, World, World, false, T - 5000, T - 10);

        // --- No readable camera ------------------------------------------------------

        Expect("[EDGE-camera-hook-follow-1] no camera and no hook waits",
            CameraHookStatus.Waiting, 0, 0, false, 0, 0);
        Expect("[EDGE-camera-hook-follow-1] no camera with a hook waits",
            CameraHookStatus.Waiting, 0, World, false, T - 5000, T - 10);
        Expect("[EDGE-camera-hook-follow-2] an unreadable address never asks for a hook",
            CameraHookStatus.Waiting, 0, World, true, T - 5000, T - 10);

        // --- Firing ------------------------------------------------------------------

        var shared = new[]
        {
            CameraHookPolicy.Evaluate(World, World, false, T, T - 5000, T - 10),
            CameraHookPolicy.Evaluate(World, World, false, T, T - 5000, 0),
            CameraHookPolicy.Evaluate(World, World, false, T, T - 10, 0),
        };
        check("[EDGE-camera-hook-follow-3] shared Update does not move",
            !shared.Contains(CameraHookStatus.NeedsHook), string.Join(", ", shared));

        Expect("[EDGE-camera-hook-follow-10] a hook that went silent is not healthy",
            CameraHookStatus.NotFiring, World, World, false, T - 5000, T - 1001);
        Expect("[EDGE-camera-hook-follow-10] a hook that never fired is not healthy",
            CameraHookStatus.NotFiring, World, World, false, T - 5000, 0);
        Expect("[EDGE-camera-hook-follow-11] a move gets a grace period",
            CameraHookStatus.Waiting, World, World, false, T - 1000, T - 1500);
        Expect("[EDGE-camera-hook-follow-11] the grace period ends",
            CameraHookStatus.NotFiring, World, World, false, T - 1001, T - 1500);
        Expect("[EDGE-camera-hook-follow-11] a firing no later than the move does not count",
            CameraHookStatus.Waiting, World, World, false, T - 10, T - 10);
        Expect("[EDGE-camera-hook-follow-11] a firing after the move counts at once",
            CameraHookStatus.OnActiveCamera, World, World, false, T - 10, T - 5);
        Expect("[EDGE-camera-hook-follow-12] slow frames stay green",
            CameraHookStatus.OnActiveCamera, World, World, false, T - 5000, T - 1000);
    }
}
