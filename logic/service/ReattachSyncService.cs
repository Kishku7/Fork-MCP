using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Fork.Logic.CustomConsole;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Fork.Logic.RoleManagement;
using Fork.ViewModel;

namespace Fork.Logic.Service;

/// <summary>
/// Synchronises Fork's in-memory player and role lists after re-attaching to a
/// running server via ForkGuard.  Called once from TryReattach after the pipe
/// and log tailer are both active.
/// </summary>
public static class ReattachSyncService
{
    /// <summary>
    /// Re-loads whitelist, banlist, and op list from disk (authoritative JSON
    /// files), then queries the live server for its current online player list.
    /// </summary>
    public static async Task SyncAsync(ServerViewModel viewModel)
    {
        ConsoleWriter.Write("[ForkGuard] Syncing server state (roles + online players)...", viewModel);

        // ── Clear existing role lists (avoid duplicates on repeated sync) ──────
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            viewModel.WhiteList.Clear();
            viewModel.BanList.Clear();
            viewModel.OPList.Clear();
        });

        // ── Re-load role lists from disk ──────────────────────────────────────
        // InitializeList is async void internally but blocks synchronously on
        // PlayerManager.GetPlayer().Result — run on a background thread so the
        // UI thread is never blocked while waiting for Mojang API responses.
        await Task.Run(() =>
        {
            RoleUpdater.InitializeList(RoleType.WHITELIST, viewModel.WhiteList, viewModel.Server);
            RoleUpdater.InitializeList(RoleType.BAN_LIST,  viewModel.BanList,   viewModel.Server);
            RoleUpdater.InitializeList(RoleType.OP_LIST,   viewModel.OPList,    viewModel.Server);
        });

        // ── Online player list via `list` command ─────────────────────────────
        SyncOnlinePlayers(viewModel);

        // ── Update IsOP on all online players ─────────────────────────────────
        // OPListChanged fires EvaluateOPs each time an op is added above, but
        // PlayerList may have been empty at that point. Re-evaluate now that
        // online players are populated.
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            foreach (ServerPlayer sp in viewModel.PlayerList)
            {
                sp.IsOP = viewModel.OPList.Any(p =>
                    string.Equals(p.Name, sp.Player?.Name, StringComparison.OrdinalIgnoreCase));
            }
            viewModel.RefreshPlayerList();
        });

        ConsoleWriter.Write("[ForkGuard] State sync complete.", viewModel);
    }

    // ── Online player sync ────────────────────────────────────────────────────

    // The reply comes back through the console like any other line, and
    // ServerViewModel.RoleInputHandler applies it in order with joins and leaves.
    private static void SyncOnlinePlayers(ServerViewModel viewModel)
    {
        viewModel.ConsoleReader?.Read("list", viewModel);
    }
}
