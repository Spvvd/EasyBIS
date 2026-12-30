using System;
using EasyBIS.Game;
using EasyBIS.Windows;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace EasyBIS;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/easybis";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly InventoryReader inventory;
    private readonly WindowSystem windows = new("EasyBIS");
    private readonly MainWindow mainWindow;
    private readonly CharacterOverlay overlay;
    private readonly InventoryOverlay inventoryOverlay;
    private readonly MeldingOverlay meldingOverlay;
    private DateTime nextScan;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework, IDataManager data,
                  IGameInventory gameInventory, IGameGui gui, IPlayerState player, ITextureProvider textures, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.framework = framework;
        this.log = log;

        config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var items = new GameItems(data.Excel);
        inventory = new InventoryReader(gameInventory, gui, player, items, config);
        mainWindow = new MainWindow(config, Save, items, inventory, player, textures, log);
        windows.AddWindow(mainWindow);
        overlay = new CharacterOverlay(config, mainWindow, gui, log);
        inventoryOverlay = new InventoryOverlay(config, mainWindow, items, gui, log);
        meldingOverlay = new MeldingOverlay(config, mainWindow, items, gui, log);

        commands.AddHandler(CommandName, new CommandInfo((_, _) => mainWindow.Toggle())
        {
            HelpMessage = "Show what you still need for your xivgear sets.",
        });
        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.Draw += overlay.Draw;
        pluginInterface.UiBuilder.Draw += inventoryOverlay.Draw;
        pluginInterface.UiBuilder.Draw += meldingOverlay.Draw;
        pluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        pluginInterface.UiBuilder.Draw -= meldingOverlay.Draw;
        pluginInterface.UiBuilder.Draw -= inventoryOverlay.Draw;
        pluginInterface.UiBuilder.Draw -= overlay.Draw;
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        commands.RemoveHandler(CommandName);
        windows.RemoveAllWindows();
    }

    private void Save() => pluginInterface.SavePluginConfig(config);

    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow < nextScan)
            return;
        nextScan = DateTime.UtcNow.AddSeconds(1);
        try
        {
            if (inventory.RememberOpenStorage())
                Save();
        }
        catch (Exception e)
        {
            log.Error(e, "Could not read the open saddlebag or retainer");
            nextScan = DateTime.UtcNow.AddMinutes(1);
        }
    }
}
