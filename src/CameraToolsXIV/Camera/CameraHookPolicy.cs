namespace CameraToolsXIV.Camera;

/// <summary>Where the camera update hook stands relative to the camera in use.</summary>
internal enum CameraHookStatus
{
    /// <summary>No readable camera, or a hook too new to have fired yet.</summary>
    Waiting,

    /// <summary>The active camera's update is not the hooked one.</summary>
    NeedsHook,

    /// <summary>The hook is in the right place but the game is not calling it.</summary>
    NotFiring,

    /// <summary>The hook is on the active camera's update and firing.</summary>
    OnActiveCamera,

    /// <summary>The active camera's update could not be hooked.</summary>
    Failed,
}

/// <summary>
/// Decides whether the camera hook is where it needs to be, and how to say so.
/// </summary>
/// <remarks>
/// Each camera type can have its own update function, and the one active at the title
/// screen is not the one the world uses. A hook that is merely installed therefore proves
/// nothing: it can sit on a camera nobody is looking through while every step an add-on
/// takes goes nowhere. Kept free of Dalamud so the harness can check it off the game.
/// </remarks>
internal static class CameraHookPolicy
{
    /// <summary>
    /// How recently the detour must have run to count as firing, and how long a hook that
    /// has just moved is given to run for the first time.
    /// </summary>
    /// <remarks>Long enough that a slow frame does not make the status line flicker.</remarks>
    public const long FiringWindowMs = 1000;

    /// <param name="activeUpdate">The active camera's update address; 0 if unreadable.</param>
    /// <param name="hookedUpdate">The address the live hook sits on; 0 if there is none.</param>
    /// <param name="activeUpdateFailed">Whether hooking the active address has failed.</param>
    /// <param name="nowMs">The current <c>Environment.TickCount64</c>.</param>
    /// <param name="movedMs">When the hook last moved; 0 for never.</param>
    /// <param name="lastDetourMs">When the detour last ran; 0 for never.</param>
    public static CameraHookStatus Evaluate(
        nint activeUpdate,
        nint hookedUpdate,
        bool activeUpdateFailed,
        long nowMs,
        long movedMs,
        long lastDetourMs)
    {
        if (activeUpdate == 0)
        {
            return CameraHookStatus.Waiting;
        }

        if (activeUpdate != hookedUpdate)
        {
            return activeUpdateFailed ? CameraHookStatus.Failed : CameraHookStatus.NeedsHook;
        }

        // Strictly after the move, so that the previous hook's last firing cannot vouch for
        // the new one.
        if (lastDetourMs > movedMs && nowMs - lastDetourMs <= FiringWindowMs)
        {
            return CameraHookStatus.OnActiveCamera;
        }

        return nowMs - movedMs <= FiringWindowMs
            ? CameraHookStatus.Waiting
            : CameraHookStatus.NotFiring;
    }

    /// <summary>The status line shown to the user.</summary>
    public static string Describe(CameraHookStatus status) => status switch
    {
        CameraHookStatus.OnActiveCamera => "Camera hook installed",
        CameraHookStatus.NotFiring => "Camera update not running",
        CameraHookStatus.Failed => "Camera hook failed -- add-ons cannot drive the camera",
        _ => "Waiting to hook the camera...",
    };
}
