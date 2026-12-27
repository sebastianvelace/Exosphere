using Exosphere.Simulation.Flight;
namespace Exosphere.Game;

using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Persistence;
using Godot;

public partial class MainMenu : Control
{
    private GridContainer _navigation = null!;
    private MarginContainer _bodyMargin = null!;
    private VBoxContainer _primaryColumn = null!;
    private Label _bodyTitle = null!;
    private Label _bodySubtitle = null!;
    private Control? _modal;
    private Button? _firstButton;
    private Control? _returnFocus;
    private readonly Dictionary<Control, FocusModeEnum> _suspendedFocus = new();
    private ScrollContainer _bodyScroll = null!;
    private PanelContainer? _modalPanel;
    private MarginContainer? _modalMargin;
    private ScrollContainer? _modalScroll;
    private Button? _featuredMissionButton;
    private Button _continueButton = null!;
    private MarginContainer _header = null!;
    private MarginContainer _footer = null!;
    private TextureRect _background = null!;
    private float _pageMargin = 96f;

    public override void _Ready()
    {
        UserInterfaceSettings.Load();
        AudioManager.ApplyVolume();
        GraphicsSettings.ApplyViewport(GetViewport());
        GetWindow().ContentScaleFactor = UserInterfaceSettings.UiScale;
        SetAnchorsPreset(LayoutPreset.FullRect);
        BuildBackground();
        BuildHeader();
        BuildBody();
        BuildFooter();
        Resized += UpdateResponsiveLayout;
        UpdateResponsiveLayout();
        ApplyEntrance();
        FocusHome();
        MaybeAutoSmokeFlight();
    }

    private async void FocusHome()
    {
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this)) return;
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || !IsInsideTree() || _modal != null) return;
        _firstButton?.GrabFocus();
        _bodyScroll.ScrollVertical = 0;
    }

    /// <summary>
    /// Private-test export smoke: <c>--exo-smoke-flight</c> opens sandbox Flight so
    /// logs show whether the loose <c>data/</c> tree beside the executable loads.
    /// </summary>
    private void MaybeAutoSmokeFlight()
    {
        bool requested = false;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--exo-smoke-flight")
            {
                requested = true;
                break;
            }
        }
        if (!requested)
        {
            foreach (string arg in OS.GetCmdlineArgs())
            {
                if (arg == "--exo-smoke-flight")
                {
                    requested = true;
                    break;
                }
            }
        }
        if (!requested)
            return;
        GD.Print("[ExportSmoke] --exo-smoke-flight: opening sandbox");
        CallDeferred(nameof(OpenSandbox));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsActionPressed("ui_cancel") && _modal != null)
        {
            CloseModal();
            GetViewport().SetInputAsHandled();
        }
    }

    private void BuildBackground()
    {
        _background = new TextureRect
        {
            Name = "OrbitalEarth",
            Texture = GD.Load<Texture2D>("res://assets/textures/menu_orbital_dossier.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_background);
        AddChild(BuildScrim("ReadabilityScrim", 0.80f, 0.30f, 0.62f));
    }

    /// <summary>
    /// Darkens the left of the picture, where the text sits, and leaves the Earth as it is. On wide
    /// windows that side is already black; it matters when a narrow one slides the globe under it.
    /// </summary>
    private static TextureRect BuildScrim(string name, float opacity, float holdUntil, float clearAt)
    {
        const int steps = 8;
        var offsets = new float[steps + 2];
        var colors = new Color[steps + 2];
        colors[0] = new Color(0.006f, 0.008f, 0.012f, opacity);
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            offsets[i + 1] = Mathf.Lerp(holdUntil, clearAt, t);
            colors[i + 1] = new Color(0.006f, 0.008f, 0.012f, opacity * (1f - Mathf.SmoothStep(0f, 1f, t)));
        }
        var scrim = new TextureRect
        {
            Name = name,
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient { Offsets = offsets, Colors = colors },
                Width = 512, Height = 1, FillFrom = Vector2.Zero, FillTo = Vector2.Right,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scrim.SetAnchorsPreset(LayoutPreset.FullRect);
        return scrim;
    }

    private void BuildHeader()
    {
        _header = new MarginContainer();
        _header.SetAnchorsPreset(LayoutPreset.TopWide);
        AddChild(_header);

        var row = new HBoxContainer();
        _header.AddChild(row);
        var brand = new Label
        {
            Text = "EXOSPHERE",
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        InterfaceTheme.ApplyLabel(brand, 24);
        brand.AddThemeColorOverride("font_color", InterfaceTheme.Text);
        row.AddChild(brand);

        var language = new Button
        {
            Text = UserInterfaceSettings.Language == InterfaceLanguage.English ? "ESPAÑOL" : "ENGLISH",
            TooltipText = "English / Español",
        };
        InterfaceTheme.StyleButton(language, minSize: new Vector2(104, 38), fontSize: 15, paddingX: 14, paddingY: 6);
        language.Pressed += ToggleLanguage;
        row.AddChild(language);
    }

    private void BuildBody()
    {
        _bodyMargin = new MarginContainer { Name = "BodyMargin" };
        _bodyMargin.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_bodyMargin);

        _bodyScroll = new ScrollContainer
        {
            Name = "HomeScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        InterfaceTheme.StyleScroll(_bodyScroll);
        _bodyMargin.AddChild(_bodyScroll);
        var page = new VBoxContainer
        {
            Name = "HomePage",
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _bodyScroll.AddChild(page);

        _primaryColumn = new VBoxContainer
        {
            Name = "PrimaryNavigation",
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
        };
        page.AddChild(_primaryColumn);

        _bodyTitle = new Label
        {
            Text = "STARSHIP\nFLIGHT 15",
            AutowrapMode = TextServer.AutowrapMode.Off,
        };
        InterfaceTheme.ApplyDisplay(_bodyTitle, 112);
        _bodyTitle.AddThemeColorOverride("font_color", Colors.White);
        _bodyTitle.AddThemeConstantOverride("line_spacing", -22);
        _primaryColumn.AddChild(_bodyTitle);

        _bodySubtitle = new Label
        {
            Text = UiText.Get("flight15_home") + "\n" + UiText.Get("flight15_label"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        InterfaceTheme.ApplyBody(_bodySubtitle, 17);
        _bodySubtitle.AddThemeColorOverride("font_color", InterfaceTheme.TextOverlay);
        _bodySubtitle.AddThemeConstantOverride("line_spacing", 5);
        _primaryColumn.AddChild(_bodySubtitle);

        // One filled action on the page. Resuming joins it only when there is something to resume.
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 12);
        actions.AddThemeConstantOverride("v_separation", 10);
        _primaryColumn.AddChild(actions);
        _featuredMissionButton = new Button { Name = "Flight15", Text = UiText.Get("flight15_details") };
        InterfaceTheme.StyleButton(_featuredMissionButton, primary: true, fontSize: 19, paddingX: 28);
        _featuredMissionButton.Pressed += ShowFlight15;
        actions.AddChild(_featuredMissionButton);
        _firstButton = _featuredMissionButton;
        string[] saves = SaveSystem.ListSaveSlots();
        _continueButton = new Button { Text = UiText.Get("continue"), Visible = saves.Length > 0 };
        InterfaceTheme.StyleButton(_continueButton, fontSize: 19, paddingX: 28);
        _continueButton.Pressed += () => ContinueSave(saves);
        actions.AddChild(_continueButton);

        _navigation = new GridContainer
        {
            Name = "MissionNavigation",
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _navigation.AddThemeConstantOverride("h_separation", 28);
        _navigation.AddThemeConstantOverride("v_separation", 0);
        _primaryColumn.AddChild(_navigation);

        AddNavButton(UiText.Get("free_flight"), ShowVehicles);
        AddNavButton(UiText.Get("vab"),
            () => GetTree().ChangeSceneToFile("res://scenes/construction/Construction.tscn"));
        AddNavButton(UiText.Get("campaign"), ShowCampaign);
        AddNavButton(UiText.Get("saves"), ShowSaves);
        AddNavButton(UiText.Get("training_title"), ShowTraining);
        AddNavButton(UiText.Get("settings"), ShowSettings);
        AddNavButton(UiText.Get("scenarios"), ShowScenarios);
        AddNavButton(UiText.Get("quit"), () => GetTree().Quit());
    }

    private void AddNavButton(string text, Action action)
    {
        var button = new Button { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        InterfaceTheme.StyleMenuRow(button, fontSize: 19);
        button.Pressed += action;
        _navigation.AddChild(button);
    }

    private void BuildFooter()
    {
        _footer = new MarginContainer();
        _footer.SetAnchorsPreset(LayoutPreset.BottomWide);
        _footer.GrowVertical = GrowDirection.Begin;
        AddChild(_footer);
        var note = new Label { Text = UiText.Get("footer_controls") };
        InterfaceTheme.ApplyLabel(note, 14);
        note.AddThemeColorOverride("font_color", InterfaceTheme.TextMuted);
        _footer.AddChild(note);
    }

    private void ApplyEntrance()
    {
        if (UserInterfaceSettings.ReducedMotion) return;
        _primaryColumn.Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween().SetParallel();
        tween.SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        tween.TweenProperty(_primaryColumn, "modulate:a", 1.0f, 0.42f);
        // A slow drift toward the globe, as from a coasting ship.
        var drift = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut).SetLoops();
        drift.TweenProperty(_background, "scale", Vector2.One * 1.045f, 45.0);
        drift.TweenProperty(_background, "scale", Vector2.One, 45.0);
    }

    private void ContinueSave(string[] saves)
    {
        if (saves.Length == 0) return;
        // Slot names are alphabetical, not timestamps. Let the player choose when
        // several saves exist instead of silently resuming the wrong flight.
        if (saves.Length > 1)
        {
            ShowSaves();
            return;
        }
        CraftLaunchRequest.Set(new LaunchIntent { Mode = "continue", SaveSlot = saves[0] });
        OpenFlight();
    }

    private void OpenSandbox()
        => LaunchVehicleScenario(
            "starship_flight7_block2_2025.json",
            "starbase",
            "manual",
            mode: "sandbox");

    private void OpenReentry()
        => LaunchVehicleScenario(
            "starship_flight7_block2_2025.json",
            "starbase",
            "starship-reentry-70km");

    private void LaunchStarshipFlight7Scenario()
        => LaunchVehicleScenario(
            "starship_flight7_block2_2025.json",
            "starbase",
            "starship-flight7-ascent");

    private void LaunchStarshipFlight12Scenario()
        => LaunchVehicleScenario(
            "starship_flight12_v3_2026.json",
            "starbase_pad2",
            "starship-flight12-ascent");

    private void LaunchFalconScenario()
        => LaunchVehicleScenario(
            "falcon9_block5_standard_2025.json",
            "kennedy",
            "falcon9-block5-ascent");

    private void LaunchNewGlennScenario()
        => LaunchVehicleScenario(
            "newglenn_7x2_public_2026.json",
            "cape_canaveral_lc36",
            "newglenn-7x2-ascent");

    private void LaunchVehicleScenario(
        string variantFile,
        string launchSiteId,
        string flightProfileId,
        string mode = "scenario")
    {
        string data = GameDataPath.Resolve();
        var catalog = PartCatalog.LoadFromDirectory(System.IO.Path.Combine(data, "parts"));
        var variant = VehicleVariantDefinition.LoadFromJson(
            System.IO.Path.Combine(data, "vehicles", variantFile));
        var craft = variant.Build(catalog).ToCraftDocument(variant.Name);
        craft.VehicleVariantId = variant.Id;
        CraftLaunchRequest.Set(new LaunchIntent
        {
            Mode = mode,
            VehicleVariantId = variant.Id,
            LaunchSiteId = launchSiteId,
            FlightProfileId = flightProfileId,
            Craft = craft,
        });
        OpenFlight();
    }

    private void ShowFlight15() => ShowModal("STARSHIP FLIGHT 15", body =>
    {
        body.AddChild(Metric(UiText.Get("site"), "STARBASE / PAD 2"));
        body.AddChild(Metric(UiText.Get("flight15_orbit"), "≈275 km"));
        body.AddChild(Description(UiText.Get("flight15_result")));
        body.AddChild(ModalButton(UiText.Get("flight15_launch"), () =>
        {
            CraftLaunchRequest.Set(new LaunchIntent
            {
                Mode = "exploration",
                FlightProfileId = Flight15Mission.AscentProfileId,
                LaunchSiteId = Flight15Mission.LaunchSiteId,
            });
            OpenFlight();
        }, primary: true));
        body.AddChild(ModalButton(UiText.Get("flight15_catch"), () => LaunchVehicleScenario(
            Flight15Mission.VehicleFile, Flight15Mission.LaunchSiteId, Flight15Mission.CatchProfileId)));
        body.AddChild(Description(UiText.Get("flight15_scope")));
        body.AddChild(ModalButton(UiText.Get("flight14_details"), ShowFlight14));
    });

    private void ShowFlight14() => ShowModal("STARSHIP FLIGHT 14", body =>
    {
        body.AddChild(Description(UiText.Get("flight14_pending")));
        body.AddChild(Metric(UiText.Get("site"), "STARBASE / BOCA CHICA"));
        body.AddChild(Metric(UiText.Get("vehicle"), "V3 ENGINEERING BASELINE / 26 PAYLOADS"));
        foreach (string key in new[] { "phase_ascent", "phase_deploy", "phase_return" })
            body.AddChild(Description(UiText.Get(key)));
        body.AddChild(Description(UiText.Get("flight14_scope")));
        body.AddChild(ModalButton(UiText.Get("flight14_launch_preview"), () =>
        {
            CraftLaunchRequest.Set(new LaunchIntent
            {
                Mode = "exploration",
                FlightProfileId = Flight14Exploration.ProfileId,
                LaunchSiteId = "starbase_pad2",
            });
            OpenFlight();
        }, primary: true));
        body.AddChild(ModalButton(UiText.Get("choose_existing_vehicle"), ShowVehicles));
    });

    private void ShowVehicles() => ShowModal(UiText.Get("vehicle_selection"), body =>
    {
        body.AddChild(Description(UiText.Get("free_flight_description")));
        string data = GameDataPath.Resolve();
        var list = RowList(body);
        foreach (var vehicle in FlightMenuCatalog.Launchers)
        {
            var variant = VehicleVariantDefinition.LoadFromJson(
                System.IO.Path.Combine(data, "vehicles", vehicle.VariantFile));
            var selected = vehicle;
            var button = ModalButton(variant.Name.ToUpperInvariant(),
                () => ShowVehicle(selected));
            button.Name = variant.Id;
            list.AddChild(button);
        }
    });

    private void ShowVehicle(MenuLauncher vehicle) => ShowModal(UiText.Get("free_flight"), body =>
    {
        string data = GameDataPath.Resolve();
        var variant = VehicleVariantDefinition.LoadFromJson(
            System.IO.Path.Combine(data, "vehicles", vehicle.VariantFile));
        body.AddChild(Description(variant.Name));
        body.AddChild(Metric(UiText.Get("site"), vehicle.SiteLabel));
        body.AddChild(Metric(UiText.Get("configuration_date"), variant.AsOfDate.ToString("yyyy-MM-dd")));
        body.AddChild(Description(UiText.Get("manual_flight_note")));
        body.AddChild(ModalButton(UiText.Get("launch_vehicle"), () =>
            LaunchVehicleScenario(vehicle.VariantFile, vehicle.SiteId, "manual", "sandbox"), true));
        body.AddChild(ModalButton(UiText.Get("change_vehicle"), ShowVehicles));
    });

    private static Label Description(string text)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        InterfaceTheme.ApplyBody(label, 16);
        label.AddThemeColorOverride("font_color", InterfaceTheme.TextOverlay);
        return label;
    }

    private void ShowScenarios() => ShowModal(UiText.Get("scenario_title"), content =>
    {
        var body = RowList(content);
        body.AddChild(ModalButton(UiText.Get("training_title"), ShowTraining));
        body.AddChild(ModalButton("FALCON 9 BLOCK 5 / KENNEDY", LaunchFalconScenario));
        body.AddChild(ModalButton(
            "NEW GLENN 7x2 / CAPE CANAVERAL SLC-36",
            LaunchNewGlennScenario));
        body.AddChild(ModalButton(
            "STARSHIP FLIGHT 7 / SHIP 33 + BOOSTER 14",
            LaunchStarshipFlight7Scenario));
        body.AddChild(ModalButton(
            "STARSHIP FLIGHT 12 / V3 + RAPTOR 3",
            LaunchStarshipFlight12Scenario));
        body.AddChild(ModalButton("STARSHIP / 70 KM ENTRY INTERFACE", OpenReentry));
        body.AddChild(ModalButton("STARSHIP / STARBASE MANUAL LAUNCH", OpenSandbox));
    });

    private void ShowTraining() => ShowModal(UiText.Get("training_title"), content =>
    {
        var body = RowList(content);
        bool spanish = UserInterfaceSettings.Language == InterfaceLanguage.Spanish;
        foreach (var training in Exosphere.Simulation.Training.TrainingDefinition.LoadAll(
                     System.IO.Path.Combine(GameDataPath.Resolve(), "training")))
        {
            string title = spanish ? training.TitleEs : training.TitleEn;
            body.AddChild(ModalButton(title.ToUpperInvariant(), () => ShowModal(title, briefing =>
            {
                briefing.AddChild(Description(spanish ? training.InstructionsEs : training.InstructionsEn));
                briefing.AddChild(ModalButton(UiText.Get("start_training"), () => LaunchTraining(training), true));
                briefing.AddChild(ModalButton(UiText.Get("training_title"), ShowTraining));
            })));
        }
    });

    /// <summary>Builds the drill's vehicle and hands it to the flight scene to be seeded.</summary>
    private void LaunchTraining(Exosphere.Simulation.Training.TrainingDefinition training)
    {
        string data = GameDataPath.Resolve();
        var catalog = PartCatalog.LoadFromDirectory(System.IO.Path.Combine(data, "parts"));
        VesselAssembly assembly;
        if (!string.IsNullOrWhiteSpace(training.VehicleVariantFile))
            assembly = VehicleVariantDefinition.LoadFromJson(
                System.IO.Path.Combine(data, "vehicles", training.VehicleVariantFile)).Build(catalog);
        else
        {
            assembly = new VesselAssembly(catalog);
            var current = assembly.AddRoot(training.VehicleParts[0]);
            foreach (string part in training.VehicleParts.Skip(1))
                current = assembly.AttachPartAutomatically(current.InstanceId, part);
        }
        CraftLaunchRequest.Set(new LaunchIntent
        {
            Mode = "training",
            TrainingId = training.Id,
            LaunchSiteId = "kennedy",
            FlightProfileId = "manual",
            Craft = assembly.ToCraftDocument(training.TitleEn),
        });
        OpenFlight();
    }

    private void ShowCampaign() => ShowModal(UiText.Get("campaign_preview"), body =>
    {
        string data = GameDataPath.Resolve();
        var campaignDefinition = CampaignDefinition.LoadFromJson(
            System.IO.Path.Combine(
                data, "campaigns", "historical_nasa_spacex.json"));
        var missionCatalog = MissionDefinitionCatalog.LoadFromDirectory(
            System.IO.Path.Combine(data, "missions"));
        CampaignSaveV2 state = SaveSystem.ReadMostRecentCampaignState();
        var service = new CampaignService(state, missionCatalog.Ordered)
        {
            UnlockAllMissions = UserInterfaceSettings.UnlockAllMissions,
        };
        bool spanish =
            UserInterfaceSettings.Language == InterfaceLanguage.Spanish;

        var description = new Label
        {
            Text = spanish
                ? campaignDefinition.DescriptionEs
                : campaignDefinition.DescriptionEn,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        InterfaceTheme.ApplyBody(description, 16);
        description.AddThemeColorOverride(
            "font_color", InterfaceTheme.TextOverlay);
        body.AddChild(description);

        var list = RowList(body);

        foreach (var entry in campaignDefinition.Missions.OrderBy(item => item.Sequence))
        {
            MissionDefinition? mission = null;
            if (entry.DefinitionId != null
                && missionCatalog.Definitions.TryGetValue(
                    entry.DefinitionId, out var foundMission))
                mission = foundMission;
            bool hasDefinition = mission != null;
            string? variantFile = hasDefinition
                ? FindVehicleVariantFile(data, mission!.VehicleVariantId)
                : null;
            bool launchSiteExists = hasDefinition
                && System.IO.File.Exists(System.IO.Path.Combine(
                    data, "launch_sites", $"{mission!.LaunchSiteId}.json"));
            bool unlocked = hasDefinition && service.CanStart(mission!.Id);
            bool playable = unlocked && variantFile != null && launchSiteExists;
            bool partial = mission?.FlightProfileId == "apollo11-lunar-landing-return";
            bool completed = state.CompletedMissionIds.Contains(entry.DefinitionId ?? "");
            string status = playable
                ? completed ? (spanish ? "COMPLETADA" : "COMPLETED")
                    : partial ? (spanish ? "PARCIAL" : "PARTIAL") : (spanish ? "LISTA" : "READY")
                : hasDefinition && !unlocked
                    ? (spanish ? "BLOQUEADA" : "LOCKED")
                    : hasDefinition
                        ? (spanish ? "VEHÍCULO PENDIENTE" : "VEHICLE PENDING")
                        : (spanish ? "PLANIFICADA" : "PLANNED");
            string buttonText =
                $"{entry.Sequence:00}  {entry.Title.ToUpperInvariant()}";
            MissionDefinition? selectedMission = hasDefinition ? mission : null;
            string? selectedVariantFile = variantFile;
            list.AddChild(ModalButton(
                buttonText,
                () =>
                {
                    ShowModal(entry.Title, briefing =>
                    {
                        briefing.AddChild(Description(selectedMission == null
                            ? UiText.Get("mission_planned")
                            : spanish ? selectedMission.SummaryEs : selectedMission.SummaryEn));
                        briefing.AddChild(Description($"{UiText.Get("mission_status")}: {status}"));
                        if (selectedMission != null)
                        {
                            if (partial) briefing.AddChild(Description(UiText.Get("apollo11_partial")));
                            var launcher = FlightMenuCatalog.Launchers.FirstOrDefault(item =>
                                item.VariantFile == System.IO.Path.GetFileName(selectedVariantFile));
                            briefing.AddChild(Metric(UiText.Get("site"), launcher?.SiteLabel ?? selectedMission.LaunchSiteId));
                            briefing.AddChild(Metric(UiText.Get("mission_date"), selectedMission.HistoricalDate.ToString("yyyy-MM-dd")));
                            if (!unlocked)
                            {
                                var prerequisites = selectedMission.PrerequisiteMissionIds
                                    .Where(id => !state.CompletedMissionIds.Contains(id))
                                    .Select(id => missionCatalog.Definitions.TryGetValue(id, out var prerequisite)
                                        ? spanish ? prerequisite.TitleEs : prerequisite.TitleEn : id);
                                briefing.AddChild(Description(UiText.Get("mission_prerequisites") + ": " + string.Join(", ", prerequisites)));
                            }
                            briefing.AddChild(ModalButton(UiText.Get("start_mission"), () =>
                            {
                                if (selectedVariantFile != null)
                                    LaunchCampaignMission(selectedMission, selectedVariantFile, state);
                            }, true, disabled: !playable));
                            if (selectedMission.Procedure.Count > 0)
                            {
                                briefing.AddChild(InterfaceTheme.SectionLabel(UiText.Get("mission_procedure")));
                                for (int i = 0; i < selectedMission.Procedure.Count; i++)
                                {
                                    var step = selectedMission.Procedure[i];
                                    briefing.AddChild(Description($"{i + 1}. "
                                        + (spanish ? $"{step.TitleEs} — {step.HintEs}" : $"{step.TitleEn} — {step.HintEn}")));
                                }
                                briefing.AddChild(Description(UiText.Get("mission_control_hint")));
                            }
                            briefing.AddChild(InterfaceTheme.SectionLabel(UiText.Get("mission_objectives")));
                            foreach (var objective in selectedMission.Objectives)
                                briefing.AddChild(Description("• " + (spanish ? objective.TitleEs : objective.TitleEn)));
                            if (selectedMission.Limits.Count > 0)
                            {
                                briefing.AddChild(InterfaceTheme.SectionLabel(UiText.Get("mission_limits")));
                                foreach (var limit in selectedMission.Limits)
                                    briefing.AddChild(Description("• " + (spanish ? limit.TitleEs : limit.TitleEn)));
                            }
                        }
                        briefing.AddChild(ModalButton(UiText.Get("back_to_missions"), ShowCampaign));
                    });
                },
                trailing: status,
                tooltip: hasDefinition
                    ? (spanish ? mission!.SummaryEs : mission!.SummaryEn)
                    : (spanish
                        ? "La definición histórica llegará con su vehículo."
                        : "Historical definition arrives with its vehicle.")));
        }
    });

    private static string? FindVehicleVariantFile(
        string dataPath,
        string vehicleVariantId)
    {
        string directory = System.IO.Path.Combine(dataPath, "vehicles");
        foreach (string path in System.IO.Directory.GetFiles(directory, "*.json"))
        {
            try
            {
                if (string.Equals(
                        VehicleVariantDefinition.LoadFromJson(path).Id,
                        vehicleVariantId,
                        StringComparison.Ordinal))
                    return path;
            }
            catch
            {
                // The strict data tests report malformed variants with better context.
            }
        }
        return null;
    }

    private void LaunchCampaignMission(
        MissionDefinition mission,
        string variantPath,
        CampaignSaveV2 campaignState)
    {
        string data = GameDataPath.Resolve();
        var catalog = PartCatalog.LoadFromDirectory(
            System.IO.Path.Combine(data, "parts"));
        var variant = VehicleVariantDefinition.LoadFromJson(variantPath);
        var craft = variant.Build(catalog).ToCraftDocument(variant.Name);
        craft.VehicleVariantId = variant.Id;
        CraftLaunchRequest.Set(new LaunchIntent
        {
            Mode = "campaign",
            MissionId = mission.Id,
            VehicleVariantId = variant.Id,
            LaunchSiteId = mission.LaunchSiteId,
            FlightProfileId = mission.FlightProfileId,
            Craft = craft,
            CampaignState = campaignState,
        });
        OpenFlight();
    }

    private void ShowSaves() => ShowModal(UiText.Get("saves"), body =>
    {
        string[] saves = SaveSystem.ListSaveSlots();
        if (saves.Length == 0)
        {
            var empty = new Label { Text = UiText.Get("no_saves") };
            InterfaceTheme.ApplyBody(empty, 16);
            empty.AddThemeColorOverride("font_color", InterfaceTheme.TextMuted);
            body.AddChild(empty);
            return;
        }
        var list = RowList(body);
        foreach (string slot in saves)
        {
            string selected = slot;
            list.AddChild(ModalButton(selected.ToUpperInvariant(), () =>
            {
                CraftLaunchRequest.Set(new LaunchIntent { Mode = "continue", SaveSlot = selected });
                OpenFlight();
            }));
        }
    });

    private void ShowSettings() => ShowModal(UiText.Get("settings_title"), body =>
    {
        var graphicsRow = SettingRow(UiText.Get("graphics_profile"), GraphicsProfileName(), () =>
        {
            GraphicsSettings.SetPreset(GraphicsSettings.Selected switch
            {
                GraphicsPreset.Automatic => GraphicsPreset.IntegratedGpu,
                GraphicsPreset.IntegratedGpu => GraphicsPreset.Quality,
                _ => GraphicsPreset.Automatic,
            });
            GraphicsSettings.ApplyViewport(GetViewport());
            ShowSettings();
        });
        graphicsRow.GetChild<Button>(1).Name = "GraphicsPreset";
        body.AddChild(graphicsRow);
        body.AddChild(Description(UiText.Get(GraphicsSettings.IsIntegrated
            ? "graphics_integrated_note" : "graphics_quality_note")));
        body.AddChild(SettingRow(UiText.Get("language"),
            UserInterfaceSettings.Language == InterfaceLanguage.English ? "ENGLISH" : "ESPAÑOL",
            ToggleLanguage));
        body.AddChild(SettingRow(UiText.Get("hud_density"),
            UiText.Get($"hud_{UserInterfaceSettings.HudDensity.ToString().ToLowerInvariant()}"), () =>
            {
                UserInterfaceSettings.CycleHudDensity();
                ShowSettings();
            }));
        body.AddChild(SettingRow(UiText.Get("unlock_all_missions"),
            UserInterfaceSettings.UnlockAllMissions ? "ON" : "OFF", () =>
            {
                UserInterfaceSettings.SetUnlockAllMissions(!UserInterfaceSettings.UnlockAllMissions);
                ShowSettings();
            }));
        body.AddChild(SettingRow(UiText.Get("pad_lighting"),
            UiText.Get(UserInterfaceSettings.PadLighting switch
            {
                PadLighting.Night => "pad_lighting_night",
                PadLighting.RealSun => "pad_lighting_real",
                _ => "pad_lighting_day",
            }), () =>
            {
                UserInterfaceSettings.SetPadLighting((PadLighting)(((int)UserInterfaceSettings.PadLighting + 1) % 3));
                ShowSettings();
            }));
        body.AddChild(SettingRow(UiText.Get("infinite_propellant"),
            UserInterfaceSettings.InfinitePropellant ? "ON" : "OFF", () =>
            {
                UserInterfaceSettings.SetInfinitePropellant(!UserInterfaceSettings.InfinitePropellant);
                ShowSettings();
            }));
        body.AddChild(SettingRow(UiText.Get("sound_volume"),
            $"{UserInterfaceSettings.SoundVolume * 100:F0}%", () =>
            {
                UserInterfaceSettings.CycleSoundVolume();
                ShowSettings();
            }));
        body.AddChild(Description(UiText.Get("sound_note")));
        body.AddChild(SettingRow(UiText.Get("motion"),
            UserInterfaceSettings.ReducedMotion ? "ON" : "OFF", () =>
            {
                UserInterfaceSettings.SetReducedMotion(!UserInterfaceSettings.ReducedMotion);
                Rebuild();
            }));
        body.AddChild(SettingRow(UiText.Get("scale"),
            $"{UserInterfaceSettings.UiScale * 100:F0}%", () =>
            {
                float next = UserInterfaceSettings.UiScale switch
                {
                    < 1.24f => 1.25f,
                    < 1.49f => 1.5f,
                    _ => 1.0f,
                };
                UserInterfaceSettings.SetUiScale(next);
                GetWindow().ContentScaleFactor = next;
                Rebuild();
            }));
    });

    private static string GraphicsProfileName()
    {
        string resolved = UiText.Get(GraphicsSettings.IsIntegrated
            ? "graphics_integrated" : "graphics_quality");
        return GraphicsSettings.Selected == GraphicsPreset.Automatic
            ? $"{UiText.Get("graphics_automatic")} / {resolved}" : resolved;
    }

    private static Control SettingRow(string label, string value, Action action)
    {
        var row = new HBoxContainer();
        var key = new Label { Text = label, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        InterfaceTheme.ApplyBody(key, 16);
        key.AddThemeColorOverride("font_color", InterfaceTheme.TextOverlay);
        row.AddChild(key);
        var button = new Button { Text = value, SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
        InterfaceTheme.StyleButton(button, minSize: new Vector2(280, 42), fontSize: 16, paddingX: 14, paddingY: 6);
        button.Pressed += action;
        row.AddChild(button);
        return row;
    }

    private void ShowModal(string titleText, Action<VBoxContainer> populate)
    {
        CloseModal(restoreFocus: false);
        var shade = new ColorRect
        {
            Color = new Color(0.004f, 0.006f, 0.009f, 0.18f),
            MouseFilter = MouseFilterEnum.Stop,
        };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        _modal = shade;

        // A page in the same column as the home screen, so the Earth stays in view beside it.
        shade.Name = "MenuModal";
        float textEdge = Size.X <= 0 ? 0.42f : Mathf.Clamp((_pageMargin + 700f) / Size.X, 0.1f, 0.99f);
        shade.AddChild(BuildScrim("ModalScrim", 0.94f, textEdge, Mathf.Min(textEdge + 0.22f, 1f)));
        _modalMargin = new MarginContainer();
        _modalMargin.SetAnchorsPreset(LayoutPreset.FullRect);
        shade.AddChild(_modalMargin);
        _modalPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _modalPanel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _modalMargin.AddChild(_modalPanel);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        _modalPanel.AddChild(column);
        _modalScroll = new ScrollContainer
        {
            Name = "ModalScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        InterfaceTheme.StyleScroll(_modalScroll);
        column.AddChild(_modalScroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12);
        // Keep the rows clear of the scroll marker.
        var inset = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        inset.AddThemeConstantOverride("margin_right", 16);
        inset.AddChild(body);
        _modalScroll.AddChild(inset);

        var title = new Label { Text = titleText.ToUpperInvariant() };
        InterfaceTheme.ApplyDisplay(title, 46);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.AddThemeColorOverride("font_color", InterfaceTheme.Text);
        column.AddChild(title);
        column.MoveChild(title, 0);
        populate(body);
        var close = new Button { Text = UiText.Get("close"), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        InterfaceTheme.StyleButton(close, minSize: new Vector2(140, 44), fontSize: 17, paddingX: 20, paddingY: 8);
        close.Pressed += CloseModal;
        column.AddChild(close);
        UpdateResponsiveLayout();
        SuspendBackgroundFocus();
        _bodyMargin.Visible = _footer.Visible = _header.Visible = false;
        var first = Descendants(body).OfType<Button>().FirstOrDefault(button => !button.Disabled);
        FocusModal(shade, first ?? close, _modalScroll);
    }

    private async void FocusModal(Control modal, Button first, ScrollContainer scroll)
    {
        // Containers need a layout pass before FollowFocus can compute a valid scroll offset.
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this)) return;
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || _modal != modal || !IsInstanceValid(modal)) return;
        UpdateResponsiveLayout();
        first.GrabFocus();
        scroll.ScrollVertical = 0;
    }

    private static Button ModalButton(
        string text,
        Action action,
        bool primary = false,
        bool disabled = false,
        string tooltip = "",
        string trailing = "")
    {
        var button = new Button
        {
            Text = text,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = HorizontalAlignment.Left,
            Disabled = disabled,
            TooltipText = tooltip,
        };
        if (primary) InterfaceTheme.StyleButton(button, true, minSize: new Vector2(0, 54), fontSize: 19);
        else InterfaceTheme.StyleMenuRow(button, trailingSpace: trailing.Length > 0 ? 190 : 0);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Pressed += action;
        if (trailing.Length > 0)
        {
            var status = new Label
            {
                Text = trailing,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            InterfaceTheme.ApplyLabel(status, 15);
            status.AddThemeColorOverride("font_color", InterfaceTheme.TextMuted);
            status.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            button.AddChild(status);
        }
        return button;
    }

    private void CloseModal() => CloseModal(restoreFocus: true);

    private void CloseModal(bool restoreFocus)
    {
        if (_modal == null) return;
        RemoveChild(_modal);
        _modal.QueueFree();
        _modal = null;
        _modalPanel = null;
        _modalScroll = null;
        _modalMargin = null;
        _bodyMargin.Visible = _footer.Visible = _header.Visible = true;
        foreach (var (control, mode) in _suspendedFocus)
            if (IsInstanceValid(control)) control.FocusMode = mode;
        _suspendedFocus.Clear();
        // A replacement modal immediately suspends background focus again.
        if (!restoreFocus) return;
        if (IsInstanceValid(_returnFocus)) _returnFocus!.CallDeferred(Control.MethodName.GrabFocus);
        else _firstButton?.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void ToggleLanguage()
    {
        UserInterfaceSettings.SetLanguage(
            UserInterfaceSettings.Language == InterfaceLanguage.English
                ? InterfaceLanguage.Spanish : InterfaceLanguage.English);
        Rebuild();
    }

    private void Rebuild() => GetTree().ReloadCurrentScene();
    private void OpenFlight() => GetTree().ChangeSceneToFile("res://scenes/flight/Flight.tscn");

    private static IEnumerable<Node> Descendants(Node root)
    {
        foreach (Node child in root.GetChildren())
        {
            yield return child;
            foreach (Node descendant in Descendants(child)) yield return descendant;
        }
    }

    private void SuspendBackgroundFocus()
    {
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus != null && !_modal!.IsAncestorOf(focus)) _returnFocus = focus;
        foreach (var control in Descendants(this).OfType<Control>())
        {
            if (_modal!.IsAncestorOf(control) || control == _modal || control.FocusMode == FocusModeEnum.None)
                continue;
            _suspendedFocus[control] = control.FocusMode;
            control.FocusMode = FocusModeEnum.None;
        }
    }

    private void UpdateResponsiveLayout()
    {
        if (_bodyMargin == null || _primaryColumn == null) return;
        // Size is already in logical UI coordinates; ContentScaleFactor has applied the scale.
        float effectiveWidth = Size.X;
        float effectiveHeight = Size.Y;
        bool compact = effectiveHeight < 820f;
        bool shortWindow = effectiveHeight < 560f;
        // The text column hangs from one left margin; the globe owns the rest of the frame.
        _pageMargin = Mathf.Clamp(effectiveWidth * 0.055f, 24f, 128f);
        _header.OffsetLeft = _pageMargin;
        _header.OffsetRight = -_pageMargin;
        _header.OffsetTop = shortWindow ? 10 : compact ? 20 : 34;
        _footer.OffsetLeft = _pageMargin;
        _footer.OffsetRight = -_pageMargin;
        _footer.OffsetBottom = shortWindow ? -8 : compact ? -18 : -32;
        _bodyMargin.OffsetLeft = _pageMargin;
        _bodyMargin.OffsetRight = -_pageMargin;
        _bodyMargin.OffsetTop = shortWindow ? 56 : compact ? 72 : 96;
        _bodyMargin.OffsetBottom = shortWindow ? -36 : compact ? -50 : -76;
        _background.PivotOffset = new Vector2(effectiveWidth, effectiveHeight * 0.45f);
        float columnWidth = Math.Min(560, Math.Max(0, effectiveWidth - 2 * _pageMargin));
        _primaryColumn.CustomMinimumSize = new Vector2(columnWidth, 0);
        _primaryColumn.AddThemeConstantOverride("separation", shortWindow ? 8 : compact ? 16 : 26);
        _navigation.Columns = effectiveWidth < 560 ? 1 : 2;
        int titleSize = shortWindow ? 40 : compact ? 76 : 116;
        _bodyTitle.AddThemeFontSizeOverride("font_size", titleSize);
        // The face carries its own leading; two lines of capitals want to sit close.
        _bodyTitle.AddThemeConstantOverride("line_spacing", (int)(-0.25f * titleSize));
        _bodySubtitle.CustomMinimumSize = new Vector2(Math.Min(500, columnWidth), 0);
        float actionHeight = shortWindow ? 42 : compact ? 50 : 58;
        if (_featuredMissionButton != null)
            _featuredMissionButton.CustomMinimumSize = new Vector2(0, actionHeight);
        _continueButton.CustomMinimumSize = new Vector2(0, actionHeight);
        foreach (Node child in _navigation.GetChildren())
            if (child is Button button)
                button.CustomMinimumSize = new Vector2(0, shortWindow ? 40 : compact ? 44 : 50);
        if (_modalPanel != null && _modalScroll != null)
        {
            foreach (var (edge, inset) in new[] { ("left", _pageMargin), ("right", _pageMargin), ("top", 64f), ("bottom", 24f) })
                _modalMargin!.AddThemeConstantOverride($"margin_{edge}", (int)inset);
            _modalPanel.CustomMinimumSize = new Vector2(Math.Max(0, Math.Min(700, effectiveWidth - 2 * _pageMargin)), 0);
            float contentHeight = _modalScroll.GetChild<Control>(0).GetCombinedMinimumSize().Y;
            _modalScroll.CustomMinimumSize = new Vector2(0,
                Math.Min(contentHeight, Math.Max(80, Math.Min(620, effectiveHeight - 240))));
        }
    }

    /// <summary>A stack of menu rows that share their hairlines.</summary>
    private static VBoxContainer RowList(Control parent)
    {
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        parent.AddChild(list);
        return list;
    }

    private static Control Metric(string label, string value)
    {
        var row = new HBoxContainer();
        var key = new Label { Text = label, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        InterfaceTheme.ApplyLabel(key, 16);
        key.AddThemeColorOverride("font_color", InterfaceTheme.TextMuted);
        row.AddChild(key);
        var val = new Label { Text = value, HorizontalAlignment = HorizontalAlignment.Right };
        InterfaceTheme.ApplyMono(val, 15);
        val.AddThemeColorOverride("font_color", InterfaceTheme.Text);
        row.AddChild(val);
        return row;
    }
}
