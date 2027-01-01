using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using DiceRealm.Tests;
using Microsoft.Extensions.Configuration;

if (args.Length is 3 or 4 && args[0] == "--walkthrough")
    return AdventureWalkthrough.Run(args[1], args[2], args.Length == 4 ? int.Parse(args[3]) : 0);

if (args.Length == 4 && args[0] == "--history-semantics-acceptance")
{
    await HistorySemanticsAcceptance.Run(args[1], args[2], args[3]);
    return 0;
}

if (args.Length is 5 or 7 && args[0] == "--prompt-semantics-acceptance")
{
    await PromptSemanticsAcceptance.Run(args[1], args[2], args[3], args[4],
        args.Length == 7 ? args[5] : null, args.Length == 7 ? args[6] : null);
    return 0;
}

if (args.Length == 2 && args[0] == "--quick-retelling-browser")
{
    await QuickRetellingTests.Browser(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--narrative-check-browser")
{
    await NarrativeCheckBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--dm-overview-browser")
{
    await DmOverviewTests.Browser(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--timeline-browser")
{
    await TimelineBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--workbench-combat-browser")
{
    await WorkbenchCombatBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--game-saves-browser")
{
    await GameSaveBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--knowledge-browser")
{
    await KnowledgeBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length is >= 3 and <= 5 && args[0] == "--map-portrait-browser")
{
    await MapPortraitBrowserFixture.Run(args[1], args[2], args.Length >= 4 ? args[3] : null, args.Length == 5 ? args[4] : null);
    return 0;
}

if (args.Length is >= 3 and <= 5 && args[0] == "--dm-position-browser")
{
    await OpeningBrowserFixture.Run(args[1], args[2], args.Length >= 4 ? args[3] : null, positionAndRolls: true, resumeUrl: args.Length == 5 ? args[4] : null);
    return 0;
}

if (args.Length is 2 or 3 && args[0] == "--play-browser" && (args.Length == 2 || args[2] == "opening"))
{
    await PlayBrowserFixture.Run(args[1], opening: args.Length == 3);
    return 0;
}

if (args.Length is 3 or 4 && args[0] == "--opening-browser")
{
    await OpeningBrowserFixture.Run(args[1], args[2], args.Length == 4 ? args[3] : null);
    return 0;
}

if (args.Length == 2 && args[0] == "--opening-library-local")
{
    await AdventureLibraryTests.OpeningLibraryAcceptance(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--adventure-library-local")
{
    await AdventureLibraryTests.LocalLibraryAcceptance(args[1]);
    return 0;
}

if (args.Length == 3 && args[0] == "--adventure-library-browser")
{
    await AdventureLibraryTests.BrowserFixture(args[1], args[2]);
    return 0;
}

if (args.Length == 2 && args[0] == "--item-search-rules")
{
    await HarnessItemSearchTests.MaintainedPackage(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--supplies-prompt-browser")
{
    await HarnessSupplyTests.BrowserFixture(args[1]);
    return 0;
}
if (args.Length == 2 && args[0] == "--supplies-rules")
{
    await HarnessSupplyTests.MaintainedAliases(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--remaining-ui-browser")
{
    await RemainingUiAcceptanceFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--ux-audit-browser")
{
    await UxAuditFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--equipment-pack-browser")
{
    await EquipmentPackTests.NativeFixture(args[1]);
    return 0;
}

if (args.Length is >= 3 and <= 4 && args[0] == "--experience-browser")
{
    await FullBuildBrowserFixture.Run(args[1], args[2], args.Length == 4 ? args[3] : null, automaticMaps: true, configurationProbe: true);
    return 0;
}

if (args.Length is >= 3 and <= 4 && args[0] == "--room-browser")
{
    await FullBuildBrowserFixture.Run(args[1], args[2], args.Length == 4 ? args[3] : null, automaticMaps: true);
    return 0;
}

if (args.Length is >= 2 and <= 4 && args[0] == "--full-build-browser")
{
    await FullBuildBrowserFixture.Run(args[1], args.Length >= 3 ? args[2] : null, args.Length == 4 ? args[3] : null);
    return 0;
}

if (args.Length == 3 && args[0] == "--resume-player-actions-browser")
{
    await PlayerActionsBrowserFixture.Resume(args[1], args[2]);
    return 0;
}

if (args.Length == 2 && args[0] == "--player-actions-browser")
{
    await PlayerActionsBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length is >= 2 and <= 4 && args[0] == "--play-combat-browser")
{
    var options = args.Skip(2).ToArray();
    await PlayCombatBrowserFixture.Run(args[1], options.FirstOrDefault(a => a != "random") ?? "fighter", options.Contains("random"));
    return 0;
}

if (args.Length == 2 && args[0] == "--standard-browser")
{
    await StandardCombatBrowserFixture.Run(args[1]);
    return 0;
}
if (args.Length == 2 && args[0] == "--natural-browser")
{
    await NaturalBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--world-scale-browser")
{
    await WorldBrowserFixture.Run(args[1], scale: true);
    return 0;
}
if (args.Length == 2 && args[0] == "--world-browser")
{
    await WorldBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--growth-browser")
{
    await AdvancementBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--harness-browser")
{
    await HarnessBrowserFixture.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--local-rules")
{
    CharacterRuleDetailsTests.RealMaintainedPackage(args[1]);
    await HarnessRulesTests.RealMaintainedPackage(args[1]);
    Console.WriteLine("PASS local maintained rules: strict loader and real Pi/MCP complete text");
    return 0;
}

var tests = new (string Name, Func<Task> Run)[]
{
    ("encounter continuation: premature delegate recoverable", EncounterContinuationTests.PrematureDelegateIsRecoverable),
    ("encounter continuation: map failure cancellation and restart", EncounterContinuationTests.MapFailureCancellationAndRestartDoNotRegenerate),
    ("encounter continuation: single attempt across inputs and restart", EncounterContinuationTests.SingleAttemptAcrossInputsAndRestart),
    ("encounter continuation: real Pi waits for map then engages original encounter", EncounterContinuationTests.RealPiWaitsForMapThenEngagesOriginalEncounter),
    ("game saves: future parent call preserves combat return", GameSaveCombatTests.ALoadedFightHandsBackToItsStoryAgain),
    ("game saves: a loaded handoff starts its fight host", GameSaveCombatTests.ALoadedHandoffStartsItsFightHost),
    ("game saves: restored map lease refuses late work", GameSaveRecoveryTests.RestoredMapLeaseCannotSendOrComplete),
    ("game saves: restore journal and corrupt payload", GameSaveRecoveryTests.JournalCommitMarkerAndCorruptPayload),
    ("game saves: new admission after restore without timeline", GameSaveTests.NewAdmissionAfterRestoreNeedsNoPriorTimeline),
    ("game saves: authority slots replay and timeline", GameSaveTests.AuthoritySlotsReplayAndTimeline),
    ("game saves: complete cold history maps workspace and current seats", GameSaveTests.CompleteHistoryMapWorkspaceAndCurrentSeats),
    ("game saves: real Pi waiting and rolled result recovery", GameSaveTests.RealPiWaitingRollRestoresWithoutAutomaticCalls),
    ("game saves: unknown call survives load and service restart", GameSaveTests.UnknownCallSurvivesSaveLoadAndServiceRestart),
    ("campaign lifecycle: death rejects actions living players continue", CampaignLifecycleTests.DeathRejectsActionsButLivingPlayersContinue),
    ("campaign lifecycle: empty downed stable and actual death", CampaignLifecycleTests.EmptyDownedStableAndActualDeath),
    ("campaign lifecycle: busy save death before next model slot", CampaignLifecycleTests.BusySaveAndDeathBeforeNextModelSlot),
    ("campaign lifecycle: dead waiting player can only cancel", CampaignLifecycleTests.DeadWaitingPlayerCannotRollOrResumeButCanCancel),
    ("NPC naming: runtime identity hidden names and dice", NpcNamingTests.RuntimeNamesAndHiddenIdentity),
    ("NPC naming: HTTP identity replay and restart", NpcNamingTests.HttpIdentityReplayAndRestart),
    ("NPC naming: people as the party knows them", NpcNamingTests.PeopleAsThePartyKnowsThem),
    ("NPC naming: combat rename and legacy modes", NpcNamingTests.CombatRenameAndLegacyStart),
    ("NPC naming: names are kept", NpcNamingTests.NamesAreKept),
    ("NPC naming: real Pi names whoever comes on", NpcNamingTests.RealPiNamesWhoeverComesOn),
    ("knowledge visibility: recipients across projections and restart", KnowledgeVisibilityTests.ActualRecipientsAcrossEveryProjectionAndRestart),
    ("knowledge visibility: explicit retelling cold source retry", KnowledgeVisibilityTests.ExplicitRetellingColdSourceRetryAndNoImplicitDisclosure),
    ("knowledge visibility: real Pi empty completion and known snapshot", KnowledgeVisibilityTests.RealPiPrivateCompletionAndCurrentKnownInformation),
    ("knowledge visibility: exact discovery and no shared map reveal", KnowledgeVisibilityTests.DiscoveryDeliveryIsExactAndRetellingDoesNotRevealMap),
("knowledge visibility: private root later public same run", KnowledgeVisibilityTests.PrivateRootNeverBecomesPublicWhenTheSameRunContinues),
    ("Opening: the table gathers, the captain begins once, late arrivals come in with their first action", AdventureOpeningTests.OneSharedOpeningBegunByTheCaptain),
    ("Opening: failed entry discoverable without retry", AdventureOpeningTests.FailedOpeningIsDiscoverableWithoutAutomaticRetry),
    ("Opening: brief falls back to public knowledge", () => { AdventureOpeningTests.BriefFallsBackToPublicKnowledge(); return Task.CompletedTask; }),
    ("Opening: narrative only and public immutable", AdventureOpeningTests.OpeningCannotExecuteActionsOrRewritePublic),
    ("DM question: real Pi restart main input and exact replay", DmQuestionTests.RealPiQuestionRestartAndMainInputAnswer),
    ("DM question: an answer is the yes", DmQuestionTests.AnAnswerIsTheYes),
    ("Quick retelling: one call publication concurrency restart", QuickRetellingTests.OneCallImmediatePublicationConcurrencyAndRestart),
    ("Quick retelling: failures unknown and Gemini", QuickRetellingTests.FailuresAndUnknownNeverRetryAndGeminiWorks),
    ("Quick retelling: timeline changed during generation", QuickRetellingTests.TimelineChangedDuringGenerationCannotPublishOrResend),
    ("Private sharing: exact source permissions replay and restart", PrivateStorySharingTests.ExactSourcePermissionsReplayAndRestart),
    ("Private sharing: model knowledge freeze old frames and cross campaign", PrivateStorySharingTests.SharedKnowledgeIsFrozenPerModelSlotAndOldFramesStayUnchanged),
    ("Private sharing: waiting roll and ruling revisions", PrivateStorySharingTests.SharingDoesNotInvalidateRollAndChangedRulingIsRejected),
    ("Shared board: hidden history and failed transaction stay private", SharedBoardPrivacyTests.RevealDoesNotPublishHiddenHistory),
    ("Shared board: map version and coordinate boundaries", SharedBoardIntentTests.MapVersionsAndMissingCoordinates),
    ("Shared board: model map race refreshes before write", SharedBoardIntentTests.ModelMapRaceRefreshesBeforeWrite),
    ("Shared board: ruling and complete NPC build boundaries", SharedBoardBoundaryTests.RulingAndBuildBoundaries),
    ("Shared board: state-only commands and legacy history", SharedBoardBoundaryTests.StateOnlyCommandsAndLegacyHistory),
    ("shared board combat: arrival draws the fight's map", SharedBoardCombatTests.ArrivalDrawsTheFightsMap),
    ("shared board combat: the engine lays out authored encounters", SharedBoardCombatTests.EngineLaysOutAuthoredEncounter),
    ("shared board combat: the party stands on the place's mark, a band seen first where the fight has it", SharedBoardCombatTests.PiecesStandWhereTheyAreWritten),
    ("Shared board: actual map encounter and reentry", SharedBoardCombatTests.ActualMapEncounterAndReentry),
    ("Shared board combat: crowded pieces take the nearest open squares", SharedBoardCombatTests.CrowdedPiecesTakeTheNearestOpenSquares),
    ("Shared board: persistent identity authority and replay", SharedBoardTests.PersistentIdentityAuthorityAndReplay),
    ("Shared board: frozen images reach both providers", SharedBoardTests.FrozenImagesReachBothProviders),
    ("Shared board: real Pi batch refresh and restart", SharedBoardTests.RealPiBatchRefreshAndRestart),
    ("Shared board: legacy activity roots read only and private", SharedBoardIntentTests.LegacyBoardRootsAreReadOnlyAndRemainPrivate),
    ("Item search: ranking normalized fuzzy text and frozen reads", HarnessItemSearchTests.RankedSearchAndFrozenReads),
    ("Item search: grounding self-proof rejection and no partial writes", HarnessItemSearchTests.GroundingRejectsSelfProofWithoutWrites),
    ("Item search: real Pi grounded claim repair and restart", HarnessItemSearchTests.RealPiSearchGroundedClaimAndRestart),
    ("Supplies: atomic stock claims concurrency and restart", HarnessSupplyTests.AtomicStockClaimsAndRestart),
    ("Supplies: first frame same-call stock and final stop through real Pi", HarnessSupplyTests.FirstFrameAndSameCallStockThroughPi),
    ("Supplies: arrival after settled observe and actual travel", HarnessSupplyTests.ArrivalAfterSettledObserveAndTravel),
    ("Supplies: local visibility and catalog boundary", HarnessSupplyTests.LocalVisibilityAndCatalogBoundary),
    ("Story intent: current scene versions variants and travel", StoryIntentContextTests.CurrentSceneVersionsAndTravel),
    ("Story intent: real Pi active skills question scope and replay", StoryIntentContextTests.RealPiUsesActiveSkillsAndQuestionScope),
    ("Story intent: actual Gemini body current arrival only", StoryIntentContextTests.NativeBodyIncludesOnlyCurrentArrival),
    ("flow v28: retrieval prioritizes names and literal targets", DmContextTests.RetrievalPrioritizesPublicNamesAndLiteralTargets),
    ("DM context: objective reveal and legacy bytes", DmContextTests.ObjectiveRevealAndLegacyBytes),
    ("DM context: sourced scene and narrow private boundary", DmContextTests.SceneKnowledgeHasSourcesAndNarrowPrivateBoundary),
    ("DM context: real Pi compact self and optional details", DmContextTests.CompactFrameAndOptionalDetailsThroughPi),
    ("DM context: source rejection atomicity", DmContextTests.AcquisitionSourcesRejectHistoricalAndPrivateReferences),
    ("DM context: continuity persistence and full history", DmContextTests.ContinuityPersistsWithoutChangingFullHistory),
    ("final narrative: real Pi one save and batch stop", HarnessFinalNarrativeTests.RealPiFinalStopsBatchAndSavesOnce),
    ("final narrative: intermediate continues", HarnessFinalNarrativeTests.IntermediateRecordContinuesWithoutFinalDuplicate),
    ("final narrative: lost journal receipt recovery", HarnessFinalNarrativeTests.AcceptedCompletionSurvivesLostToolJournal),
    ("final narrative: done tool recovers after later game changes", HarnessFinalNarrativeTests.DoneToolRecoversAfterLaterGameChangesWithProviderDisabled),
    ("equipment packs: exact contents merge and sourced weight", EquipmentPackTests.ContentsAndMerge),
    ("equipment packs: identity availability and atomic rejection", EquipmentPackTests.IdentityAndAtomicRejections),
    ("equipment packs: HTTP replay rollback concurrency and restart", EquipmentPackTests.HttpReplayRollbackAndRestart),
    ("equipment packs: other seat cannot unpack owned inventory", EquipmentPackTests.OtherSeatCannotUnpackOwnedInventory),
    ("inventory weight: source identity quantities and carried only", InventoryWeightTests.Projection),
    ("inventory weight: capacity matrix and shared sourced metadata", InventoryWeightTests.CapacityAndMetadata),
    ("character rule details: metadata without text or carried inventory", CharacterRuleDetailsTests.ItemFactsWithoutText),
    ("inventory weight: HTTP authorization pure reads and nullable compatibility", InventoryWeightTests.HttpPureRead),
    ("wearables: ordinary robe exact identity no armor HTTP persistence", WearableEquipmentTests.OrdinaryRobeIdentityNoArmorAndHttpPersistence),
    ("wearables: slots independent instances and availability", WearableEquipmentTests.SlotsInstancesAndAvailability),
    ("wearables: own attunement rest limits transfer and missing inventory", WearableEquipmentTests.AttunementOwnRestLimitTransferAndMissingInventory),
    ("wearables: five actual effects AC sources runtime projection", WearableEquipmentTests.FiveActualEffectsArmorSourcesAndRuntimeProjection),
    ("wearables: death saves and real death", WearableEquipmentTests.DeathSavesAndRealDeath),
    ("wearables: self in the frame and exact rules ID", WearableEquipmentTests.SelfAndExactRulesId),
    ("wearables: HTTP replay concurrency restart permission pure reads", WearableEquipmentTests.HttpReplayConcurrencyRestartPermissionAndPureReads),
    ("wearables: acquisition version boundary replay loss new tool ID", WearableEquipmentTests.AcquisitionVersionBoundaryReplayLossAndNewToolId),
    ("wearables: missing attunement HTTP details self replay restart", WearableEquipmentTests.MissingAttunementHttpDetailsSelfAndRestart),
    ("wearables: real Pi v21 direct wearing own attunement consent", WearableEquipmentTests.RealPiV21WearDirectAttunementOwnConsent),
    ("ready weapons: multiple carried and explicit active weapon", ReadyWeaponsTests.MultipleReadyAndActive),
    ("ready weapons: creation and standard attacks drops", ReadyWeaponsTests.CreationAndStandardCombat),
    ("ready weapons: rogue and monk limited martial training", ReadyWeaponsTests.LimitedMartialTraining),
    ("ready weapons: a new character's hands hold its Light pair and ranged weapon", ReadyWeaponsTests.InitialHands),
    ("ready weapons: HTTP replay and restart", ReadyWeaponsTests.HttpReplayAndRestart),
    ("accounts: login logout password and restart", AccountTests.LoginLogoutPasswordAndRestart),
    ("accounts: configured initial admin password", AccountTests.ConfiguredInitialAdminPassword),
    ("accounts: user management revocation and AI operator authorization", AccountTests.ManagementRevocationAndOperatorAuthorization),
    ("accounts: campaign ownership and restart", AccountTests.CampaignOwnershipAndRestart),
    ("accounts: room fingerprints across sessions restart and legacy", AccountTests.RoomFingerprintAcrossSessionsAndLegacy),
    ("accounts: corrupt records and login limiter", AccountTests.CorruptRecordsAndLoginLimiter),
    ("model request log: recovered retry alerts preserve audit", ModelRequestLogTests.RecoveredRetriesLeaveAlertsButKeepAudit),
    ("model request log: bodies status and masked keys", ModelRequestLogTests.RecordsBodiesStatusAndMasksKeys),
    ("model request log: in-flight entry and bounded retention", ModelRequestLogTests.InFlightEntryVisibleAndRetentionBounded),
    ("model request log: admin global and host campaign boundaries", ModelRequestLogTests.AdminGlobalAndHostCampaignBoundaries),
    ("accounts: list isolation preserves healthy records and ownership", AccountTests.ListIsolationKeepsHealthyAndHidesUnknownRecords),
    ("AI settings: image settings frozen calls and legacy receipts", AiSettingsTests.ImageSettingsAndFrozenCalls),
    ("automatic map public evidence excludes model prose and hidden geography", AutomaticMapTests.PublicEvidenceIsFrozenAndModelProseExcluded),
    ("AI settings: native helper probe narration preparation and snapshot", AiSettingsTests.NativeHelperProtocolAcrossConsumers),
    ("AI settings: runtime numbers hold at once", AiSettingsTests.RuntimeNumbersHoldAtOnce),
    ("AI settings: operator authorization receipts and restart", AiSettingsTests.HttpAuthorizationAndAtomicReceipts),
    ("AI settings: new calls change without mutating inflight", AiSettingsTests.NewCallsChangeInflightDoesNot),
    ("AI settings: explicit probe helper and actual token accounting", AiSettingsTests.ExplicitProbeAndHelper),
    ("AI settings: preparation acceptance snapshot and legacy endpoint", AiSettingsTests.PreparationFrozenBeforeUnknownAndLegacyEndpoint),
    ("host only: creation routes and empty management", HostOnlyCampaignTests.CreationRoutesAndEmptyManagement),
    ("host only: player authority and full join", HostOnlyCampaignTests.HostCannotPlayAndPlayerCanJoin),
    ("host only: restart and invalid legacy null", HostOnlyCampaignTests.RestartAndInvalidLegacyNull),
    ("host only: initial recruitment and capacity", HostOnlyCampaignTests.InitialRecruitmentAndCapacity),
    ("host only: player inventory and story settlement", HostOnlyCampaignTests.ItemsAndStoryBelongToActingPlayer),
    ("full build only: creation gates and no side effects", FullBuildOnlyTests.CreationRequiresCompleteBuild),
    ("full build only: all creation routes", FullBuildOnlyTests.AllCreationRoutesRequireBuild),
    ("full build only: atomic join and replacement", FullBuildOnlyTests.JoinAndReplacementAreAtomic),
    ("full build only: the AI writes who the character is around the player's own words", FullBuildOnlyTests.PersonaKeepsThePlayersWords),
    ("party rest: eligibility team clock and recovery", PartyRestTests.TeamClockEligibilityAndRecovery),
    ("party rest: until an hour of the day", PartyRestTests.RestUntilAnHour),
    ("table stores: goes along or stays", TableStoresTests.GoesAlongOrStays),
    ("table stores: takes and puts once", TableStoresTests.TakesAndPutsOnce),
    ("table stores: counts out what a text describes", TableStoresTests.CountsOutWhatATextDescribes),
    ("table board: notes clues and handouts", TableStoresTests.BoardIsEverybodys),
    ("scene pressure: a standoff is moved on", TableStoresTests.StandoffIsMovedOn),
    ("places: unseen ones keep their titles", TableStoresTests.UnseenPlacesKeepTheirTitles),
    ("party award: experience split and items to named members", PartyAwardTests.SplitsExperienceAndGivesItemsToNamedMembers),
    ("experience: written awards come once when earned", ExperienceAwardTests.WrittenAwardsComeOnceWhenEarned),
    ("content checks: a bad failure falls", ExperienceAwardTests.ABadFailureFalls),
    ("revival: the dead pay first", RevivalTests.TheDeadPayFirst),
    ("revival: what is missing is owed", RevivalTests.WhatIsMissingIsOwed),
    ("revival: place time and level decide", RevivalTests.PlaceTimeAndLevelDecide),
    ("experience: encounters pay without the host", ExperienceAwardTests.EncountersPayWithoutTheHost),
    ("encounter fit: strength, not numbers, follows difficulty and party size", EncounterFitTests.StrengthNotNumbersFollowsDifficultyAndPartySize),
    ("encounter fit: settled fights keep their foes", EncounterFitTests.SettledFightsKeepTheirFoes),
    ("encounter fit: package monsters keep person and surrender", EncounterFitTests.PackageMonstersKeepPersonAndSurrender),
    ("standard combat: death on one's own turn passes it", EncounterFitTests.DeathOnOnesOwnTurnPassesIt),
    ("encounter fit: a crowded fight runs its rounds", EncounterFitTests.ACrowdedFightRunsItsRounds),
    ("party hand: given, shared, taken and split without the host", PartyHandTests.HandsOverWithoutTheHost),
    ("party hand: help lifts the next check once", PartyHandTests.HelpLiftsTheNextCheck),
    ("party hand: signals live for a moment", PartyHandTests.SignalsReachTheTable),
    ("party hand: hands over the battle map are seen by the others", PartyHandTests.HandsOverTheMapAreSeen),
    ("party hand: private news told to one teammate alone", PartyHandTests.TellsOneTeammateAlone),
    ("party pay: change from a purse and refusal when short", PartyAwardTests.PaysWithChangeAndRefusesWhatTheyCannotAfford),
    ("magic items: adventure definitions, base gear, AC and attunement", MagicItemTests.AdventureItemsCarryTheirMechanics),
    ("magic items: weapon bonus, extra damage and maximum damage", MagicItemTests.WeaponBonusesAndExtraDamage),
    ("magic items: adventure definitions are validated", MagicItemTests.AdventureMagicItemsAreValidated),
    ("magic items: charged items cast spells, break and recharge", MagicItemTests.ChargedItemsCastAndRecharge),
    ("magic items: potions and scrolls", MagicItemTests.PotionsAndScrolls),
    ("magic items: spell records spend their source", MagicItemTests.SpellRecordsSpendTheirSource),
    ("magic items: boots and the Forge of Spells", MagicItemTests.BootsAndTheForge),
    ("magic items: carried, attuned or given away, the host still answers", WearableEquipmentTests.AdventureMagicItemsReachTheHost),
    ("party rest HTTP: permissions own choices concurrent receipts restart", PartyRestTests.HttpOwnChoicesAndRestart),
    ("party rest HTTP: legacy entry rejection and frozen receipt", PartyRestTests.LegacyEntryAndReceipt),
    ("natural actions: sheet effects and recording compatibility", NaturalActionTests.SheetEffectsAndRecordingCompatibility),
    ("standard combat missiles real Pi: plan own consent and restart", StandardCombatPiTests.MissilePlanToOwnConsent),
    ("standard combat missiles HTTP: allocation consent foreign Shield race and restarts", StandardMissileHttpTests.AllocationsAndForeignShieldRestartExactlyOnce),
    ("standard combat missiles: allocation cancel source and dice", StandardMissileTests.AllocationCancellationAndExactDarts),
    ("standard combat missiles: all Shield responses before damage", StandardMissileTests.AllShieldDecisionsPrecedeEveryDamage),
    ("standard combat missiles: simultaneous damage and concentration tail", StandardMissileTests.SimultaneousDamageAndConcentrationTail),
    ("standard combat mastery: Slow adjusts existing Dash gain", StandardMasteryTests.SlowAdjustsAlreadyGrantedDash),
    ("standard combat mastery: Sap and Vex consume and expire", StandardMasteryTests.SapAndVexConsumptionAndExpiry),
    ("standard combat mastery: optional Slow and Topple exact sources", StandardMasteryTests.OptionalSlowAndToppleHaveExactSources),
    ("standard combat mastery: optional opportunity and corrupt effects", StandardMasteryTests.OptionalOpportunityAndCorruptEffects),
    ("standard combat DEX area: cover and blocked point", StandardDexAreaTests.CoverFromCenterAndBlockedPoint),
    ("standard combat DEX area: caster friend Dodge and reopen", StandardDexAreaTests.SphereIncludesCasterAndDodgePersistsThroughWait),
    ("standard combat DEX area: incapacitated automatic failure", StandardDexAreaTests.IncapacitatedDexSaveNeverRolls),
    ("standard combat area HTTP: foreign own wait and restart", StandardSpellHttpTests.AreaForeignWaitAndRestart),
    ("standard combat area: friendly saves and concentration queue", StandardAreaTests.FriendlyAreaWaitsThroughConcentration),
    ("standard combat area: Hadar half damage and reactions", StandardAreaTests.HadarTargetsHalfDamageAndReactionSuppression),
    ("standard combat monsters: exact XMM fortitude and vulnerability", StandardAreaTests.ExactXmmFortitudeCriticalAndVulnerability),
    ("standard combat spells HTTP: cancel foreign race restart and receipt", StandardSpellHttpTests.SpellWaitsCancelConcurrencyRestart),
    ("monster stat blocks: catalog", MonsterStatsTests.CatalogReadsStatBlocks),
    ("spell cards: one valid card per catalog spell", () => { Check.Equal(AdvancementCatalog.Get().Spells.Length, SpellCards.All.Count);
        Check.True(SpellCards.Get("burning-hands") is { Target: "area", Area.Shape: "cone", Save: "dexterity", Half: true, Upcast: [{ Count: 1, Die: 6 }], Complete: true });
        return Task.CompletedTask; }),
    ("monster effects: grapple and escape", MonsterEffectTests.GrappleAndEscape),
    ("monster effects: condition with repeated save", MonsterEffectTests.ConditionWithRepeatedSave),
    ("monster effects: drain until long rest", MonsterEffectTests.DrainUntilLongRest),
    ("monster effects: breath weapon recharges", MonsterEffectTests.BreathWeaponRecharges),
    ("monster effects: a monster casts a spell", MonsterEffectTests.MonsterCastsASpell),
    ("monster effects: Counterspell stops it", MonsterEffectTests.CounterspellStopsAMonstersSpell),
    ("monster effects: Globe of Invulnerability", MonsterEffectTests.GlobeKeepsSpellsOut),
    ("monster traits: magic and legendary resistance", MonsterEffectTests.SpellSavesMeetMagicAndLegendaryResistance),
    ("monster traits: parry and uncanny dodge", MonsterEffectTests.ParryAndUncannyDodge),
    ("monster traits: pack tactics and regeneration", MonsterEffectTests.PackTacticsAndRegeneration),
    ("monster traits: auras and death burst", MonsterEffectTests.AurasAndDeathBurst),
    ("bloodied: a jelly splits", BloodiedTests.AJellySplits),
    ("bloodied: the halves rejoin when the party leaves", BloodiedTests.TheHalvesRejoinWhenThePartyLeaves),
    ("bloodied: a gnoll rampages", BloodiedTests.AGnollRampages),
    ("bloodied: a swarm bites less", BloodiedTests.ABloodiedSwarmBitesLess),
    ("bloodied: Preserve Life", BloodiedTests.PreserveLife),
    ("combat cover: a bystander is no cover", ManeuverTests.ABystanderIsNoCover),
    ("maneuvers: grapple and drag", ManeuverTests.GrappleAndDrag),
    ("maneuvers: hide, strike and be found", ManeuverTests.HideStrikeAndBeFound),
    ("maneuvers: a clear view finds the hidden", ManeuverTests.AClearViewFindsTheHidden),
    ("maneuvers: a readied attack waits", ManeuverTests.AReadiedAttackWaits),
    ("maneuvers: trip, precision and sweep", ManeuverTests.TripAndPrecision),
    ("maneuvers: menace, goad and rally", ManeuverTests.MenaceGoadAndRally),
    ("maneuvers: parry and riposte", ManeuverTests.ParryAndRiposte),
    ("maneuvers: a Champion's Heroic Rally", ManeuverTests.HeroicRally),
    ("monster stat blocks: combat plays multiattack and resistances", MonsterStatsTests.CombatPlaysTheStatBlock),
    ("monster stat blocks: adventure enemy by monster id", MonsterStatsTests.AdventureNamesAMonster),
    ("standard combat holds: Sleep", StandardMarkTests.Logged(StandardHoldTests.SleepDeepensThenDamageWakes)),
    ("standard combat holds: Entangle", StandardMarkTests.Logged(StandardHoldTests.EntangleHoldsUntilConcentrationEnds)),
    ("standard combat holds: smites", StandardMarkTests.Logged(StandardHoldTests.SmitesRideTheHit)),
    ("spell cards: Chromatic Orb leaps", StandardMarkTests.Logged(SpellCardTests.ChromaticOrbLeaps)),
    ("spell cards: Armor of Agathys chills", StandardMarkTests.Logged(SpellCardTests.ArmorOfAgathysChillsMeleeAttackers)),
    ("spell cards: Witch Bolt arcs", StandardMarkTests.Logged(SpellCardTests.WitchBoltArcsOnLaterTurns)),
    ("spell cards: Hideous Laughter", StandardMarkTests.Logged(SpellCardTests.HideousLaughterHoldsProneAndSavesOnDamage)),
    ("spell cards: Dissonant Whispers flee", StandardMarkTests.Logged(SpellCardTests.DissonantWhispersSendsItFleeing)),
    ("spell cards: Heroism temp HP", StandardMarkTests.Logged(SpellCardTests.HeroismGivesTempHpEachTurn)),
    ("spell cards: Sanctuary wards", StandardMarkTests.Logged(SpellCardTests.SanctuaryTurnsAttackersAway)),
    ("spell cards: Shillelagh", StandardMarkTests.Logged(SpellCardTests.ShillelaghStaffStrikesWithWisdom)),
    ("spell cards: True Strike", StandardMarkTests.Logged(SpellCardTests.TrueStrikeAttacksWithCharisma)),
    ("spell cards: Grease", StandardMarkTests.Logged(SpellCardTests.GreaseTripsWhoEntersOrStays)),
    ("spell cards: Scorching Ray", StandardMarkTests.Logged(HigherSpellTests.ScorchingRayFiresThreeRays)),
    ("spell cards: Spiritual Weapon", StandardMarkTests.Logged(HigherSpellTests.SpiritualWeaponStrikesEveryTurn)),
    ("spell cards: Mass Healing Word", StandardMarkTests.Logged(HigherSpellTests.MassHealingWordHealsEveryone)),
    ("spell cards: Evard's Black Tentacles", StandardMarkTests.Logged(HigherSpellTests.BlackTentaclesStrikeOnceATurn)),
    ("spell cards: Fireball scroll check", StandardMarkTests.Logged(HigherSpellTests.FireballScrollNeedsTheCheck)),
    ("spell cards: Ice Storm", StandardMarkTests.Logged(HigherSpellTests.IceStormDealsBothTypes)),
    ("spell cards: Melf's Acid Arrow", StandardMarkTests.Logged(HigherSpellTests.AcidArrowSplashesOnAMiss)),
    ("spell cards: Harm", StandardMarkTests.Logged(HigherSpellTests.HarmLowersTheMaximum)),
    ("spell cards: Lesser Restoration", StandardMarkTests.Logged(HigherSpellTests.LesserRestorationEndsPoison)),
    ("spell cards: Aid", StandardMarkTests.Logged(HigherSpellTests.AidRaisesTheMaximum)),
    ("spell cards: Mirror Image", StandardMarkTests.Logged(HigherSpellTests.MirrorImageTakesAHit)),
    ("spell cards: Invisibility", StandardMarkTests.Logged(HigherSpellTests.InvisibilityEndsOnAttacking)),
    ("spell cards: Moonbeam", StandardMarkTests.Logged(HigherSpellTests.MoonbeamMovesOntoAFoe)),
    ("spell cards: Spirit Guardians", StandardMarkTests.Logged(HigherSpellTests.SpiritGuardiansFollowTheCaster)),
    ("spell cards: Call Lightning", StandardMarkTests.Logged(HigherSpellTests.CallLightningStrikesAgain)),
    ("spell cards: Vampiric Touch", StandardMarkTests.Logged(HigherSpellTests.VampiricTouchDrinks)),
    ("spell cards: Stinking Cloud", StandardMarkTests.Logged(HigherSpellTests.StinkingCloudChokes)),
    ("spell cards: Misty Step", StandardMarkTests.Logged(HigherSpellTests.MistyStepTeleports)),
    ("spell cards: Summon Beast", StandardMarkTests.Logged(HigherSpellTests.SummonBeastFights)),
    ("spell cards: Animate Objects", StandardMarkTests.Logged(HigherSpellTests.AnimateObjectsMakesSeveral)),
    ("spell cards: Dominate Monster", StandardMarkTests.Logged(HigherSpellTests.DominateMonsterTurnsFoe)),
    ("spell cards: Eyebite", StandardMarkTests.Logged(HigherSpellTests.EyebitePicksItsCurse)),
    ("spell cards: Confusion", StandardMarkTests.Logged(HigherSpellTests.ConfusionRollsItsTurn)),
    ("spell cards: Blink", StandardMarkTests.Logged(HigherSpellTests.BlinkSlipsAway)),
    ("spell cards: Heat Metal", StandardMarkTests.Logged(HigherSpellTests.HeatMetalBurnsEachTurn)),
    ("spell cards: Divine Word", StandardMarkTests.Logged(HigherSpellTests.DivineWordByHitPoints)),
    ("spell cards: Crown of Madness", StandardMarkTests.Logged(HigherSpellTests.CrownOfMadnessNeedsKeeping)),
    ("spell cards: Steel Wind Strike", StandardMarkTests.Logged(HigherSpellTests.SteelWindStrikesEachOnce)),
    ("spell cards: Lightning Arrow", StandardMarkTests.Logged(StandardHoldTests.LightningArrowOnAMiss)),
    ("spell cards: Fount of Moonlight", StandardMarkTests.Logged(StandardHoldTests.FountOfMoonlightGlares)),
    ("spell cards: Enlarge/Reduce", StandardMarkTests.Logged(HigherSpellTests.EnlargeAndReduce)),
    ("spell cards: Dragon's Breath", StandardMarkTests.Logged(HigherSpellTests.DragonsBreathExhales)),
    ("spell cards: Bestow Curse", StandardMarkTests.Logged(HigherSpellTests.BestowCurseForcesDodge)),
    ("spell cards: Phantasmal Force", StandardMarkTests.Logged(HigherSpellTests.PhantasmalForceHurtsOnCastersTurn)),
    ("spell cards: Swift Quiver", StandardMarkTests.Logged(StandardHoldTests.SwiftQuiverShootsTwice)),
    ("spell cards: Gust of Wind", StandardMarkTests.Logged(HigherSpellTests.GustOfWindPushes)),
    ("spell cards: Grasping Vine", StandardMarkTests.Logged(HigherSpellTests.GraspingVinePullsAndGrapples)),
    ("spell cards: Circle of Power", StandardMarkTests.Logged(HigherSpellTests.CircleOfPowerGuards)),
    ("spell cards: Fly", StandardMarkTests.Logged(HigherSpellTests.FlyLifts)),
    ("spell cards: Prismatic Spray", StandardMarkTests.Logged(HigherSpellTests.PrismaticSprayRollsRays)),
    ("spell cards: Conjure Minor Elementals", StandardMarkTests.Logged(HigherSpellTests.MinorElementalsAddDamage)),
    ("spell cards: Conjure Elemental", StandardMarkTests.Logged(HigherSpellTests.ConjureElementalGrabs)),
    ("spell cards: Faithful Hound", StandardMarkTests.Logged(HigherSpellTests.FaithfulHoundBites)),
    ("spell cards: Wall of Ice", StandardMarkTests.Logged(HigherSpellTests.WallOfIceRisesUnderAFoe)),
    ("spell cards: Wind Wall", StandardMarkTests.Logged(StandardHoldTests.WindWallDeflectsArrows)),
    ("spell cards: Resilient Sphere", StandardMarkTests.Logged(HigherSpellTests.ResilientSphereSealsAFoe)),
    ("spell cards: Levitate", StandardMarkTests.Logged(HigherSpellTests.LevitateLiftsOutOfReach)),
    ("spell cards: Antilife Shell", StandardMarkTests.Logged(HigherSpellTests.AntilifeShellKeepsOut)),
    ("spell cards: Arcane Vigor", StandardMarkTests.Logged(HigherSpellTests.ArcaneVigorSpendsHitDice)),
    ("spell cards: Cordon of Arrows", StandardMarkTests.Logged(HigherSpellTests.CordonOfArrowsShoots)),
    ("spell cards: Dispel Evil and Good", StandardMarkTests.Logged(HigherSpellTests.DispelEvilAndGoodDismisses)),
    ("spell cards: Dispel Magic", StandardMarkTests.Logged(HigherSpellTests.DispelMagicEndsASpell)),
    ("spell cards: Gaseous Form", StandardMarkTests.Logged(HigherSpellTests.GaseousFormAndFeignDeath)),
    ("spell cards: Banishing Smite", StandardMarkTests.Logged(StandardHoldTests.BanishingSmiteSendsAway)),
    ("spell cards: Yolande's Regal Presence", StandardMarkTests.Logged(HigherSpellTests.RegalPresenceThrowsDown)),
    ("spell cards: Mordenkainen's Sword", StandardMarkTests.Logged(HigherSpellTests.MordenkainensSwordStrikesAgain)),
    ("spell cards: Blindness/Deafness", StandardMarkTests.Logged(HigherSpellTests.BlindnessOrDeafness)),
    ("spell cards: Hypnotic Pattern", StandardMarkTests.Logged(HigherSpellTests.HypnoticPatternIsShakenOff)),
    ("spell cards: Ray of Enfeeblement", StandardMarkTests.Logged(HigherSpellTests.RayOfEnfeeblementWeakens)),
    ("spell cards: Haste", StandardMarkTests.Logged(HigherSpellTests.HasteGivesAnAttack)),
    ("spell cards: Slow", StandardMarkTests.Logged(HigherSpellTests.SlowHalvesTheFoe)),
    ("spell cards: Revivify", StandardMarkTests.Logged(HigherSpellTests.RevivifyInAFight)),
    ("spell cards: Raise Dead", StandardMarkTests.Logged(HigherSpellTests.RaiseDeadAfterAnHour)),
    ("spell cards: Power Word Kill", StandardMarkTests.Logged(HigherSpellTests.PowerWordKillDecidesByHitPoints)),
    ("spell cards: Fire Shield", StandardMarkTests.Logged(HigherSpellTests.FireShieldChill)),
    ("spell cards: Conjure Celestial", StandardMarkTests.Logged(HigherSpellTests.ConjureCelestialHealsAndSears)),
    ("spell cards: Wall of Force", StandardMarkTests.Logged(HigherSpellTests.WallOfForceBlocks)),
    ("spell cards: Guardian of Faith", StandardMarkTests.Logged(HigherSpellTests.GuardianOfFaithRunsOut)),
    ("spell cards: Phantasmal Killer", StandardMarkTests.Logged(HigherSpellTests.PhantasmalKillerHurtsOnAFailedSave)),
    ("spell cards: Otto's Dance", StandardMarkTests.Logged(HigherSpellTests.OttosDanceHoldsInPlace)),
    ("spell cards: Banishment", StandardMarkTests.Logged(HigherSpellTests.BanishmentSendsAway)),
    ("spell cards: Flesh to Stone", StandardMarkTests.Logged(HigherSpellTests.FleshToStonePetrifies)),
    ("spell cards: Regenerate", StandardMarkTests.Logged(HigherSpellTests.RegenerateOutsideAFight)),
    ("spell cards: Conjure Barrage", StandardMarkTests.Logged(HigherSpellTests.ConjureBarrageNeedsAWeapon)),
    ("spell cards: Grease on empty ground", StandardMarkTests.Logged(SpellCardTests.GreaseLaysOnEmptyGround)),
    ("spell cards: Command", StandardMarkTests.Logged(SpellCardTests.CommandGrovelsAndApproaches)),
    ("spell cards: Resistance", StandardMarkTests.Logged(SpellCardTests.ResistanceCutsTheBlow)),
    ("spell cards: Compelled Duel turns the foe", StandardMarkTests.Logged(SpellCardTests.CompelledDuelTurnsTheFoe)),
    ("spell cards: Compelled Duel breaks", StandardMarkTests.Logged(SpellCardTests.CompelledDuelBreaks)),
    ("spell cards: Animal Friendship", StandardMarkTests.Logged(SpellCardTests.AnimalFriendshipCharmsABeast)),
    ("exploration spells: Bless across a fight", ExplorationSpellTests.BlessCarriesIntoTheFightAndBack),
    ("exploration spells: Cure Wounds", ExplorationSpellTests.CureWoundsHealsACompanion),
    ("exploration spells: Prayer of Healing", ExplorationSpellTests.PrayerOfHealingRests),
    ("exploration spells: Heroes' Feast", ExplorationSpellTests.HeroesFeastRaisesHitPoints),
    ("exploration spells: Guidance and Bless dice", ExplorationSpellTests.GuidanceAndBlessLendTheirDice),
    ("exploration spells: Mage Armor", ExplorationSpellTests.MageArmorEndsWithArmor),
    ("exploration spells: materials", ExplorationSpellTests.MaterialsGateTheCast),
    ("exploration harm: trap damage and timed poison", ExplorationHarmTests.TrapDamagesAndPoisonsUntilItWearsOff),
    ("exploration harm: only stated or tabled damage", ExplorationHarmTests.OnlyStatedOrTabledDamage),
    ("exploration harm: falls and massive damage", ExplorationHarmTests.FallDropsAndMassiveDamageKills),
    ("exploration harm: concentration", ExplorationHarmTests.DamageTestsConcentration),
    ("exploration harm: a fall to 0 asks for death saves", ExplorationHarmTests.FallToZeroAsksForDeathSaves),
    ("exploration harm: a trap catches the whole party", ExplorationHarmTests.TrapCatchesTheWholeParty),
    ("exploration harm: a trap catches named teammates", ExplorationHarmTests.TrapCatchesNamedTeammates),
    ("exploration harm: an empty seat rolls at once", ExplorationHarmTests.AnEmptySeatRollsAtOnce),
    ("exploration: a teammate acting voids neither a question nor a roll", ExplorationHarmTests.TeammateActsWhileWaiting),
    ("evasion: traps outside a fight", EvasionTests.TrapsOutsideAFight),
    ("evasion: a rogue against a breath weapon", MonsterEffectTests.RogueEvadesTheBreath),
    ("exploration dying: saves, stable and waking", ExplorationDyingTests.SavesUntilStableThenWakes),
    ("exploration dying: companions stabilize or heal", ExplorationDyingTests.CompanionsStabilizeOrHeal),
    ("exploration dying: a fight over the fallen", ExplorationDyingTests.AFightOverTheFallen),
    ("party condition: bound members stay", PartyConditionTests.BoundMembersStay),
    ("captivity: arms are taken and given back", CaptivityTests.ArmsAreTakenAndGivenBack),
    ("captivity: an unconscious party can be carried off", CaptivityTests.TheUnconsciousCanBeCarriedOff),
    ("captivity: the march opens no road", CaptivityTests.TheMarchOpensNoRoad),
    ("captivity: foes march along", CaptivityTests.FoesMarchAlong),
    ("captivity: companions go where the party goes", CaptivityTests.CompanionsGoWhereThePartyGoes),
    ("world memory: closed matters are settled by id", CaptivityTests.ClosedMattersAreSettledById),
    ("narrative check: a quote may have a stray word", CaptivityTests.QuotesMayHaveAStrayWord),
    ("world memory: the same matter is one record", CaptivityTests.TheSameMatterIsOneRecord),
    ("board: pieces stand before the party", CaptivityTests.PiecesStandBeforeTheParty),
    ("captivity: people are meant by id or whole name", CaptivityTests.PeopleAreMeantByIdOrWholeName),
    ("tools: an unasked reason is left out", CaptivityTests.AnUnaskedReasonIsLeftOut),
    ("checks: teammates' rolls reach the host", CaptivityTests.TeammatesRollsReachTheHost),
    ("spell cards: Guidance escape", MonsterEffectTests.GuidanceHelpsTheEscape),
    ("spell cards: Toll the Dead wounded die", StandardMarkTests.Logged(SpellCardTests.TollTheDeadWoundedDie)),
    ("spell cards: Thorn Whip pulls", StandardMarkTests.Logged(SpellCardTests.ThornWhipPulls)),
    ("spell cards: Color Spray blinds", StandardMarkTests.Logged(SpellCardTests.ColorSprayBlindsUntilCasterTurnEnds)),
    ("spell cards: Ice Knife bursts on a miss", StandardMarkTests.Logged(SpellCardTests.IceKnifeBurstsOnAMiss)),
    ("spell cards: Mind Sliver takes from the next save", StandardMarkTests.Logged(SpellCardTests.MindSliverTakesFromTheNextSave)),
    ("spell cards: Entangle frees only itself", StandardMarkTests.Logged(SpellCardTests.EntangleFreesOnlyItself)),
    ("standard combat holds: Ensnaring Strike", StandardMarkTests.Logged(StandardHoldTests.EnsnaringStrikeRestrains)),
    ("standard combat holds: Wrathful Smite and Divine Smite", StandardMarkTests.Logged(StandardHoldTests.WrathfulSmiteFrightensAndDivineSmiteAddsDice)),
    ("spell cards: Hellish Rebuke answers damage", StandardMarkTests.Logged(SpellCardTests.HellishRebukeAnswersDamage)),
    ("spell cards: Produce Flame lights then hurls", StandardMarkTests.Logged(SpellCardTests.ProduceFlameLightsThenHurls)),
    ("standard combat waves: Thunderwave push", StandardMarkTests.Logged(StandardWaveTests.ThunderwavePushesOnAFailedSave)),
    ("standard combat waves: Burning Hands half", StandardMarkTests.Logged(StandardWaveTests.BurningHandsHalvesOnASave)),
    ("standard combat waves: Inflict Wounds and False Life", StandardMarkTests.Logged(StandardWaveTests.InflictWoundsTouchesAndFalseLifeShields)),
    ("standard combat marks: Bless while concentrating", StandardMarkTests.Logged(StandardMarkTests.BlessAddsToAlliesWhileConcentrating)),
    ("standard combat marks: Guiding Bolt advantage", StandardMarkTests.Logged(StandardMarkTests.GuidingBoltGrantsTheNextAttackAdvantage)),
    ("standard combat marks: Bane then Shield of Faith", StandardMarkTests.Logged(StandardMarkTests.BaneFailsTheSaveAndShieldOfFaithReplacesIt)),
    ("standard combat marks: Hex damage and move", StandardMarkTests.Logged(StandardMarkTests.HexAddsDamageAndMovesAfterAKill)),
    ("standard combat marks: Hunter's Mark and Divine Favor", StandardMarkTests.Logged(StandardMarkTests.HuntersMarkAndDivineFavorRideWeaponHits)),
    ("standard combat marks: Faerie Fire outline", StandardMarkTests.Logged(StandardMarkTests.FaerieFireOutlinesFailedSaves)),
    ("standard combat marks: Faerie Fire waits for a friend", StandardMarkTests.Logged(StandardMarkTests.FaerieFireWaitsForACaughtFriend)),
    ("standard combat spells: shield pauses damage and expires", StandardSpellTests.ShieldPausesDamageAndExpires),
    ("standard combat: attack preview matches the roll", StandardSpellTests.AttackPreviewMatchesTheRoll),
    ("standard combat spells: concentration save replacement and duration", StandardSpellTests.ConcentrationWaitOwnSaveReplacementAndDuration),
    ("standard combat spells: ward failure incapacitation and closed encounter", StandardSpellTests.WardFailureIncapacitationAndClosedEncounter),
    ("standard combat spells: healing source and action economy", StandardSpellTests.HealingSourcesAndActionEconomy),
    ("combat presentation: settled moments dice and waits", CombatPresentationTests.CapturesSettledMomentsWithoutChangingDiceOrWaits),
    ("combat presentation: frozen audience deep copy and old null", CombatPresentationTests.FrozenAudienceDeepCopyAndOldNull),
    ("combat narration real Pi: terminal story before return", CombatNarrationHttpTests.TerminalBeatBeforeReturn),
    ("combat narration real Pi: sequential beats receipts and history", CombatNarrationHttpTests.RealPiSequentialBeatsReceiptsAndHistory),
    ("combat narration real Pi: standalone action keeps fresh input", CombatNarrationHttpTests.StandaloneActionKeepsFreshInput),
    ("combat narration real Pi: direct command automatic continuation", CombatNarrationHttpTests.DirectCommandContinuesWithoutNewInput),
    ("combat narration real Pi: missile plan edits are not narrated", CombatNarrationHttpTests.MissilePlanEditsAreNotNarrated),
    ("combat narration: a yield that ends the fight is told once", CombatNarrationHttpTests.YieldThatEndsTheFightIsToldOnce),
    ("combat narration: struck down before the first turn", CombatNarrationHttpTests.StruckDownBeforeTheFirstTurn),
    ("combat narration: deeds name the doer and the mastery", CombatNarrationTests.DeedsNameTheDoerAndTheMastery),
    ("combat narration: the dead keep what they dropped", CombatNarrationTests.TheDeadKeepWhatTheyDropped),
    ("combat narration: enemy turns run to the next player decision", CombatNarrationTests.EnemyTurnsRunToThePlayerAndRestart),
    ("combat narration: idle turns keep audit and death wait", CombatNarrationTests.IdleTurnsKeepAuditAndDeathWait),
    ("combat narration: reactions death and legacy", CombatNarrationTests.ReactionsDeathAndLegacy),
    ("combat narration: Shield concentration and private audience", CombatNarrationTests.ShieldConcentrationAndPrivateAudience),
    ("standard combat: pickup respects hands and training", StandardCombatTests.PickUpHonorsHandsAndTraining),
    ("standard combat weapons: longbow normal long and out of range", StandardRangedTests.LongbowRangeBands),
    ("standard combat weapons: ranged attack while threatened", StandardRangedTests.RangedAttackWhileThreatened),
    ("standard combat weapons: ammunition spent, bundle opened and exhausted", StandardRangedTests.AmmunitionIsSpentAndRunsOut),
    ("standard combat weapons: thrown dagger lands in target space", StandardRangedTests.ThrownDaggerLandsInTargetSpace),
    ("standard combat weapons: Reach weapon at ten feet", StandardRangedTests.ReachWeaponStrikesAtTenFeet),
    ("standard combat weapons: Loading limits one shot per action", StandardRangedTests.LoadingAllowsOneShotPerAction),
    ("standard combat weapons: switching sets in a fight", StandardRangedTests.SwitchingSetsInAFight),
    ("standard combat weapons: Archery and Dueling", StandardRangedTests.ArcheryAndDueling),
    ("standard combat features: walking a whole route", StandardFeatureTests.WalkingTheWholeRoute),
    ("standard combat features: walking through others", StandardFeatureTests.WalkingThroughOthers),
    ("standard combat: the fallen rise and the helpless pass", StandardFeatureTests.TheFallenRiseAndTheHelplessPass),
    ("standard combat: the winners get up", StandardFeatureTests.WinnersGetUp),
    ("standard combat features: Rage, Reckless Attack and Frenzy", StandardFeatureTests.RageAndRecklessAttack),
    ("standard combat features: Sneak Attack and rogue bonus actions", StandardFeatureTests.SneakAttackAndRogueBonusActions),
    ("standard combat features: Light extra attack, Nick, Cleave, Push and Shove", StandardFeatureTests.LightExtraAttackNickCleaveAndPush),
    ("scene music: the kind of place, and a mood that stays with it", SceneMusicTests.PlaceAndMood),
    ("combat ground: fire burns, an edge drops, a walk goes round", GroundTests.FireAndEdge),
    ("combat ground: fire with the adventure's own numbers", GroundTests.WrittenFire),
    ("Standard combat tether: held until it tears loose", TetherTests.HeldUntilItTearsLoose),
    ("Standard combat flight: for the door the adventure names", FlightTests.RunsForItsDoor),
    ("Standard combat flight: at the host's call, cornered it fights", FlightTests.RunsAtTheHostsCall),
    ("Standard combat flight: out by a door in the rock", FlightTests.LeavesThroughADoorInTheRock),
    ("Standard combat flight: the last one left, and one hurt to half", FlightTests.RunsWhenFewAreLeftOrHurt),
    ("Standard combat flight: a stat block keeps what the author wrote", FlightTests.StatBlocksKeepWhatIsWritten),
    ("combat ground: a stack comes down on those behind it", GroundTests.Topple),
    ("combat ground: foes cut off from everyone still act", GroundTests.CutOffFoesStillAct),
    ("standard combat features: Martial Arts and Focus Points", StandardFeatureTests.MonkMartialArtsAndFocus),
    ("standard combat features: Divine Smite and Lay on Hands", StandardFeatureTests.PaladinSmiteAndLayOnHands),
    ("standard combat features: Help, potion, Relentless Endurance, Improved Critical and Luck", StandardFeatureTests.HelpPotionEnduranceAndImprovedCritical),
    ("standard combat features: companion healing and Mage Armor outside combat", StandardFeatureTests.CompanionHealingAndMageArmorOutsideCombat),
    ("standard combat cantrips: Fire Bolt hit miss critical and range", StandardCantripTests.FireBoltHitMissAndCritical),
    ("standard combat cantrips: dice scale at levels 5 11 17", StandardCantripTests.CantripDiceScaleWithLevel),
    ("standard combat cantrips: Sacred Flame save ignores cover", StandardCantripTests.SacredFlameSaveIgnoresCover),
    ("standard combat cantrips: Vicious Mockery disadvantage", StandardCantripTests.ViciousMockeryGivesDisadvantageOnNextAttack),
    ("standard combat cantrips: Ray of Frost and Shocking Grasp riders", StandardCantripTests.RayOfFrostAndShockingGraspRiders),
    ("standard combat cantrips: Eldritch Blast beams and Sorcerous Burst types", StandardCantripTests.EldritchBlastBeamsAndSorcerousBurstTypes),
    ("standard combat cantrips: Produce Flame and Thorn Whip", StandardCantripTests.ProduceFlameNeedsTheFlameFirst),
    ("standard combat real Pi: public context consent and restart", StandardCombatPiTests.PublicContextConsentAndRestart),
    ("DM overview: permissions private data and read-only", DmOverviewTests.PermissionsPrivacyAndReadOnly),
    ("DM overview: empty host and combat coexist", DmOverviewTests.EmptyHostAndCombat),
    ("workbench combat: host-only consent read-only and timeline", WorkbenchCombatTests.HostOnlyConsentAndTimeline),
    ("workbench combat: initiative waits only for the table", WorkbenchCombatTests.InitiativeWaitsOnlyForTheTable),
    ("workbench combat: stale blocked and narrow projection", WorkbenchCombatTests.StaleBlockedAndNarrowProjection),
    ("workbench combat: hidden battle existing visibility", WorkbenchCombatTests.HiddenBattleUsesExistingVisibility),
    ("workbench combat: complete wait text and archived read", WorkbenchCombatTests.CompleteWaitingTextAndArchivedRead),
    ("combat narration real Pi: movement refreshes remaining input", CombatNarrationHttpTests.MovementNarrationRefreshesOriginalInput),
    ("automatic death save real Pi: narration next round and wake", CombatNarrationHttpTests.AutomaticDeathSaveContinuesNarratedBattle),
("automatic death save HTTP: turn request consent restart and next round", StandardCombatHttpTests.AutomaticDeathSaveStillNeedsOwnRoll),
("automatic death save HTTP: fallen seat owns confirmation", StandardCombatHttpTests.AutomaticDeathSaveBelongsToTheFallenSeat),
("standard combat HTTP: consent seats concurrency and restart", StandardCombatHttpTests.ConsentSeatsRestartAndReplay),
    ("standard combat HTTP: authorized corruption preservation", StandardCombatHttpTests.CorruptionIsAuthorizedAndPreserved),
    ("standard combat HTTP: new member after battle and join replay", StandardCombatHttpTests.NewMemberAfterBattleKeepsHistoricalBoardAndJoinReplay),
    ("standard combat: explicit mode cover geometry and frozen v8", StandardCombatTests.ExplicitModeAndGeometry),
    ("standard combat: a truce ends the fight for both sides", StandardCombatTests.ATruceEndsTheFightForBothSides),
    ("standard combat: a telling never voids a roll", StandardCombatTests.ATellingNeverVoidsARoll),
    ("standard combat: players learn of foes from the story", StandardCombatTests.PlayersLearnOfFoesFromTheStory),
    ("standard combat: players learn of rooms from the story", StandardCombatTests.PlayersLearnOfRoomsFromTheStory),
    ("standard combat: an ambush surprises who noticed nothing", StandardCombatTests.AmbushSurpriseFromPassivePerception),
    ("Standard combat: blades reach past low cover", StandardCombatTests.BladesReachPastLowCover),
    ("standard combat: a party that crept up surprises the enemy", StandardCombatTests.CreptUpPartySurprisesEnemies),
    ("standard combat: open ground without a map", StandardCombatTests.OpenGroundWithoutAMap),
    ("standard combat: a drawn weapon is in hand", StandardCombatTests.DrawnWeaponIsInHand),
    ("standard combat: an absent member is covered by a teammate", StandardCombatTests.AbsentMemberIsCoveredByATeammate),
    ("standard combat: reaction pauses before movement", StandardCombatTests.ReactionPausesBeforeMovement),
    ("standard combat: lethal damage death saves and stable recovery", StandardCombatTests.LethalDamageDeathAndRecovery),
    ("Standard combat: a stunt the host rules on", StandardCombatTests.AStuntTheHostRulesOn),
    ("Standard combat: surrender at threshold and on the host's call", StandardCombatTests.SurrenderAtThresholdAndOnTheHostsCall),
    ("Standard combat: an encounter settled before initiative", StandardCombatTests.SettledBeforeInitiative),
    ("natural effects: abilities items and frozen commands", NaturalActionTests.AbilitiesItemsAndFrozenCommands),
    ("natural effects: source spells and actual class scaling", NaturalActionTests.SpellsSourcesAndClassScaling),
    ("natural effects: verified consequences stay within root", NaturalActionTests.VerifiedConsequencesStayWithinRoot),
    ("natural effects real Pi: said is done, once", NaturalActionHttpTests.RealPiHealsOnceAndReplays),
    ("natural actions: a skill is picked under one line", NaturalActionHttpTests.ASkillIsPickedUnderOneLine),
    ("natural effects HTTP: story consequence is confirmed", NaturalActionHttpTests.StoryConsequenceIsConfirmed),
    ("world scale: 8192 indexed records bounded projection and pagination", WorldScaleTests.LargeIndexedWorldAndPaging),
    ("world scale: pending overlay corrections indexes and atomic receipts", WorldScaleTests.OverlayAndAtomicReceipts),
    ("world scale: corruption authorization and frozen v6", WorldScaleTests.CorruptionAuthorizationAndFrozenContract),
    ("world scale real Pi: beyond legacy cursor and restart", WorldScaleTests.RealPiBeyondLegacyCursor),
    ("world maps: automatic public associations and map isolation", WorldMapTests.AutomaticPublicAssociationsAndMapIsolation),
    ("world maps: anchors fail closed and bounded", WorldMapTests.AnchorsFailClosedAndBounded),
    ("world routes: corrupt save preserved", WorldMapTests.CorruptSavePreserved),
    ("world routes: pure plans topology and visibility", WorldRouteTests.PurePlansTopologyAndVisibility),
    ("world routes: the host's word stands over the script", WorldRouteTests.TheHostsWordStandsOverTheScript),
    ("story advance: the host rules how far the story has come", WorldRouteTests.TheStoryAdvancesByTheHostsRuling),
    ("adventure book: the chapter rides with the rules", WorldRouteTests.TheChapterRidesWithTheRules),
    ("adventure book: it opens where the party stands", WorldRouteTests.TheBookOpensWhereThePartyStands),
    ("tool shelf: the rare ones wait until they are wanted", HarnessDmToolsTests.TheRareToolsWaitOnTheShelf),
    ("world routes HTTP: authority receipts and restart", WorldRouteTests.AuthorityAndAtomicReceipts),
    ("world routes real Pi: rule travel and replay", WorldRouteTests.RealPiRulesTravelsAndReplays),
    ("advancement arcanum: replacement preserves consumption and history", AdvancementArcanumTests.ReplacementPreservesSpentUsesAndHistory),
    ("advancement arcanum: invalid choices and corrupt ownership", AdvancementArcanumTests.InvalidChoicesAndCorruptOwnershipAreRejected),
    ("advancement arcanum HTTP: actual growth race and reopen", AdvancementArcanumHttpTests.ActualGrowthReplacementRaceAndReopen),
    ("advancement arcanum: corrupt counters and frozen legacy", AdvancementArcanumTests.CorruptCountersRejectKeepMulticlassAndLegacyReopens),
    ("advancement rest choices Pi: own source confirmation and restart", AdvancementRestChoicePiTests.OfferedSourceWaitsForOwnConfirmation),
    ("advancement rest choices HTTP: own window race and restart", AdvancementRestChoiceHttpTests.OwnWindowRaceAndRestart),
    ("advancement rest choices: lineage sources and one-use rest window", AdvancementRestChoiceTests.LineageRestWindowAndSources),
    ("advancement rest choices: Land replacement and later growth", AdvancementRestChoiceTests.LandReplacementSurvivesLaterGrowth),
    ("advancement rest choices: one mastery spell and independent resistance", AdvancementRestChoiceTests.MasteryOneSpellAndIndependentResistances),
    ("advancement source ownership HTTP: source revocation race and restart", AdvancementSourceOwnershipHttpTests.SourceRevocationPersistsAndReplays),
    ("advancement source ownership: initial order cantrips and replacements", AdvancementSourceOwnershipTests.OrderCantripMovesOnceAndCanBeReplaced),
    ("advancement source ownership: invocation revocation and free routes", AdvancementSourceOwnershipTests.InvocationSourceRevokedAndFreeRoutesPreserved),
    ("advancement source ownership: legacy transfer only on growth", AdvancementSourceOwnershipTests.LegacyTransfersOnlyOnExplicitGrowth),
    ("advancement invocations: repeated bindings and replacement limits", AdvancementInvocationTests.RepeatBindingsAndReplacementLimits),
    ("advancement invocations: current Warlock cantrip eligibility", AdvancementInvocationTests.BindingEligibilityUsesCurrentWarlockCantrips),
    ("advancement invocations: legacy single binding compatibility", AdvancementInvocationTests.LegacySingleBindingRemainsReadable),
    ("advancement lessons HTTP: retired sources replay and corrupt ledger", AdvancementLessonHttpTests.RevocationRegrantReceiptsAndCorruptLedger),
    ("advancement lessons: distinct feats and Tough removal", AdvancementLessonTests.DistinctOriginFeatsAndNegativeToughDelta),
    ("advancement lessons: revoked skills preserve independent class training", AdvancementLessonTests.SkillRevocationKeepsLaterIndependentTraining),
    ("advancement lessons: Magic Initiate routes and retired uses", AdvancementLessonTests.MagicInitiateRevocationAndSpentUses),
    ("advancement lessons: dormant expertise and independent repeatable feat", AdvancementLessonTests.ExpertiseAndIndependentRepeatableFeat),
    ("advancement lessons: tools weapons and corrupt sources", AdvancementLessonTests.ToolsWeaponsAndCorruptSources),
    ("advancement: verified catalogue and pure level 2-20 progression", AdvancementTests.CatalogAndPureProgression),
    ("advancement: multiclass slots and preservation", AdvancementTests.MulticlassAndPreservation),
    ("advancement: all 48 subclass level paths", AdvancementTests.AllSubclassProgressions),
    ("advancement HTTP: authority receipts concurrency and restart", AdvancementHttpTests.AuthorityReceiptsAndRestart),
    ("advancement: higher spell preparation and invalid records", AdvancementHttpTests.HigherPreparationAndInvalidRecords),
    ("advancement: retained spell source choices reject mixed lists", AdvancementRestTests.RetainedSourceChoices),
    ("advancement: multiclass hit dice and level-bounded Arcane Recovery", AdvancementRestTests.MultiClassDiceAndArcaneRecovery),
    ("advancement HTTP: selected hit die consent concurrency and restart", AdvancementRestHttpTests.DeferredPoolSelectionAndRestart),
    ("advancement HTTP: review seats different-ID races and revoked replays", AdvancementAuthorityTests.SeatsReviewRaceAndRevocation),
    ("advancement: pending choices cannot authorize growth", AdvancementAuthorityTests.OutstandingChoiceBlocksPreview),
    ("advancement: acquired mixed proficiencies and energy resistance", AdvancementFeatTests.MixedTrainingAndPermanentResistance),
    ("advancement: growth lists each feat once", AdvancementFeatTests.GrowthListsEachFeatOnce),
    ("advancement: repeated Magic Initiate sources and spell routes", AdvancementFeatTests.RepeatedMagicInitiateUsesDifferentListsAndBothCastingRoutes),
    ("advancement: initial Magic Initiate spell replacement and spent uses", AdvancementSpellChangeTests.InitialFeatReplacementPreservesSourcesAndSpentUses),
    ("advancement: repeated feat replacement across class levels", AdvancementSpellChangeTests.RepeatedFeatReplacementIsIndependentOfClassLevel),
    ("advancement: species spells at total character levels", AdvancementSpellChangeTests.SpeciesSpellsFollowCharacterLevelAndOriginalLineage),
    ("advancement: Ranger free uses follow class level", AdvancementSpellChangeTests.RangerUsesFollowClassLevelNotProficiency),
    ("advancement HTTP: spell replacement resources and restart", AdvancementSpellChangeHttpTests.ReplacementReceiptPersistsAndReplays),
    ("advancement: corrupt spell eligibility and subclass history rejected", AdvancementStateTests.RejectsEarlySpellsAndSubclassHistoryChanges),
    ("long memory: archive selection over 1200 actions", HarnessLongMemoryTests.ArchiveSelectionOverLongHistory),
    ("long memory: compacted unknown is never resent and corruption is preserved", HarnessLongMemoryTests.CompactedUnknownAndCorruption),
    ("protected context: real Pi complete native chain and exact restart", HarnessGeminiTests.ProtectedChainThroughRealPiAndRestart),
    ("protected context: transport rejection and frozen retry body", HarnessGeminiTests.ProtectedTransportAndFrozenRetry),
    ("protected context: failure notice preserves settled effects", HarnessGeminiTests.ProtectedFailureNoticeKeepsSettledEffects),
    ("protected context: response usage without preflight or estimates", HarnessGeminiTests.ProtectedResponseUsageWithoutPreflight),
    ("history pipeline: publication and failure keep originals", HarnessHistoryPipelineTests.PublicationAndFailureKeepOriginals),
    ("history pipeline: background publication affects later slots", HarnessHistoryPipelineTests.BackgroundPublicationOnlyChangesLaterSlots),
    ("history summary: layered coverage and source races", HarnessHistorySummaryTests.LayeredCoverageAndSourceRaces),
    ("history summary: recent in detail, older in brief", HarnessHistorySummaryTests.RecentInDetailOlderInBrief),
            ("history summary: too long a history goes shorter at once", HarnessHistorySummaryTests.TooLongAHistoryGoesShorterAtOnce),
            ("history summary: published brief precedes transport", HarnessHistorySummaryTests.PublishedBriefPrecedesTransport),
    ("history summary: persistence restore and frozen Pi slots", HarnessHistorySummaryTests.PublishedHistoryPersistenceAndFrozenPiSlots),
            ("history pipeline: actual usage growth and missing usage", HarnessHistoryPipelineTests.ActualUsageGrowthAndMissingUsage),
    ("history sources: each occurrence has its own ref, place and turn", HarnessHistoryTests.EachOccurrenceHasItsOwnRefPlaceAndTurn),
    ("history sources: closed source parts and public audience", HarnessHistoryTests.SourcePartsClosureAndPublicAudience),
    ("history sources: story eligibility and exact settled results", HarnessHistoryTests.StoryEligibilityAndExactSettledResults),
    ("history sources: public peer search and exact expansion through Pi", HarnessHistoryTests.PublicPeerSearchAndExactExpansionThroughPi),
    ("runtime rules preflight: strict read-only directory and preserved versions", RuntimeCommandsTests.ReadOnlyRulesPreflight),
    ("harness wire: exact block lines and UTF8 boundaries", HarnessWireTests.ExactBlockLinesAndUtf8Boundaries),
    ("harness parallel: real Pi workers and isolated cancellation", HarnessParallelTests.IndependentRealPiWorkersAndCancellation),
    ("per-map scale: physical subdivision and unknown rejection", MapScaleTests.PhysicalSubdivisionAndUnknown),
    ("per-map scale: same instances across maps and combat", MapScaleTests.SameInstancesAcrossMapsAndCombat),
    ("per-map scale: metadata HTTP restart and replay", MapScaleTests.MetadataHttpRestartAndReplay),
    ("per-map scale: default current-map combat and consent restart", MapScaleTests.DefaultCurrentMapCombatAndConsentRestart),
    ("per-map scale: real Pi selected image and same-instance placement", MapScaleHarnessTests.SelectMapReceiptAndFrozenImage),
    ("per-map scale: local request beside town and restart replay", MapScaleHarnessTests.LocalRequestBesideTownAndReplay),
    ("per-map scale: frozen metadata versions and read-only frames", MapScaleHarnessTests.FrozenMetadataVersions),
    ("DM position v39: party placement without consent, player boundary and replay", DmPositionTests.PartyPlacementAndMovementWithoutConsent),
    ("DM position: the opening asks nobody for a place on the map", DmPositionTests.OpeningNeedsNoPlacement),
    ("combat prompt v54: built-in and custom real Pi delegation restart replay", HarnessCombatPromptTests.BuiltInSourceDelegatesAndStaysFrozen),
    ("DM helper: authoritative read-only tools", HarnessDmToolsTests.AuthoritativeReadOnlyTools),
    ("DM helper: real Pi direct tools", HarnessDmToolsTests.RealPiDirectTools),
    ("local Chinese rules: strict packages and complete pagination", HarnessRulesTests.StrictPackagesAndCompletePagination),
    ("local Chinese rules: authorized read only and no candidates", HarnessRulesTests.AuthorizedReadOnlyAndNoCandidates),
    ("local Chinese rules real Pi: pinned edition and restart", HarnessRulesTests.RealPiPinnedEditionAndRestart),
    ("local Chinese rules: interrupted reads never rebase", HarnessRulesTests.InterruptedReadsNeverRebase),
    ("harness world search: public projection pagination and bounds", HarnessWorldSearchTests.PublicSearchPaginationAndBounds),
    ("harness world search: shared authority and atomic rejection", HarnessWorldSearchTests.SharedAuthorityAndAtomicRejection),
    ("harness world search additional: existing candidate authorization stays separate", HarnessWorldSearchTests.SearchPreservesOnlyExistingCandidateAuthorization),
    ("harness world search: reference expiry and cross-run isolation", HarnessWorldSearchTests.ReferenceLeasesExpireAndNeverCrossRuns),
    ("harness world search real Pi: business update and restart", HarnessWorldSearchTests.RealPiBusinessUpdateAndRestart),
    ("harness world search: interrupted read and committed write recovery", HarnessWorldSearchTests.InterruptedReadAndCommittedWriteRecovery),
    ("harness efficiency: unchanged memory retains provenance", HarnessEfficiencyTests.UnchangedMemoryRetainsProvenance),
    ("harness efficiency: unchanged memory narrative receipt and restart", HarnessEfficiencyTests.UnchangedMemoryNarrativeReceiptAndRestart),
    ("harness Gemini flow: offered tools and native board history", HarnessGeminiTests.CurrentOfferedToolsAndNativeBoardHistory),
    ("harness Gemini flow: board tools through real Pi", HarnessGeminiTests.BoardToolsThroughRealPi),
    ("flow v28: explicit own placement without second consent", SharedBoardIntentTests.ExplicitOwnPlacementExecutesOnceWithoutSecondConsent),
    ("harness Gemini: native transport and private metadata", HarnessGeminiTests.TransportPartsAndPrivateMetadata),
    ("harness Gemini: missing IDs ordered parts and parallel tools", HarnessGeminiTests.MissingNativeIdsAndMultiToolResponses),
    ("harness Gemini: preflight and explicit endpoint configuration", HarnessGeminiTests.PreflightAndExplicitConfiguration),
    ("harness Gemini: strict outputs and safe diagnostics", HarnessGeminiTests.StrictOutputsAndSafeDiagnostics),
    ("harness Gemini real Pi: consent restart and exact replay", HarnessGeminiTests.RealPiConsentRestartAndReplay),
    ("harness Gemini: changed provider and unknown never retry", HarnessGeminiTests.ChangedProviderAndUnknownAreNotRetried),
    ("harness Gemini: malformed credentials never become unknown", HarnessGeminiTests.InvalidCredentialsNeverBecomeUnknown),
    ("business adventure API boundary", AdventureBusinessTests.Run),
    ("roll aids: offered and settled in order", RollAidsTests.OfferedAndSettledInOrder),
    ("roll aids: a Luck Point gives Advantage", RollAidsTests.LuckGivesAdvantage),
    ("roll aids: a bard hands a companion a die", RollAidsTests.BardHandsACompanionADie),
    ("roll aids: chosen with a scene check roll", ExplorationHarmTests.AidsChosenWithTheRoll),
    ("roll aids: fight attack rolls and death saves", RollAidsTests.FightRolls),
    ("roll aids: death saves, host checks and authored checks outside fights", RollAidsTests.OtherRolls),
    ("roll aids: a bard inspires an ally in a fight", RollAidsTests.BardInspiresInAFight),
    ("channel divinity: turn undead and divine spark", ChannelDivinityTests.TurnUndeadAndDivineSpark),
    ("channel divinity: spark heals, a paladin senses", ChannelDivinityTests.SparkHealsAndPaladinSenses),
    ("harness real Pi: process fault isolation and same-campaign rejection", HarnessPiIsolationTests.ProcessExitReleasesQueueWithoutReplayingUnknown),
    ("harness real Pi: active cancellation and host shutdown isolation", HarnessPiIsolationTests.ActiveCancellationAndHostStopRemainIsolated),
    ("harness discovery: own seat and safe progress", HarnessReadTests.OwnSeatDiscoveryAndSafeProgress),
    ("harness discovery: restart legacy metadata and unknown slots", HarnessReadTests.RestartLegacyMetadataAndUnknownDiscovery),
    ("harness discovery: closed runs and legacy campaigns", HarnessReadTests.ClosedRunsAndLegacyCampaigns),
    ("harness discovery: precise historical progress and read-only restart", HarnessReadTests.HistoricalProgressSurvivesNewRoundsAndRestart),
    ("harness discovery: host safe progress and chat identity", HarnessReadTests.HostProgressAndChatIdentity),
    ("harness discovery: exact step requests results and legacy restart", HarnessReadTests.HostStepRequestsAndResults),
    ("harness inventory: real Pi acquisition persistence and replay", HarnessInventoryTests.AcquisitionsPersistThroughPiAndReplay),
    ("harness inventory: strict boundary and plain narrative", HarnessInventoryTests.StrictAcquisitionBoundaryAndPlainNarrative),
    ("combat prompt: independent source versions replay and restart", HarnessCombatPromptTests.SeparateVersionedSourceAndReplay),
    ("combat session: interrupted second delegation stop and revoked grant", CombatAgentRedelegationTests.MissingFirstInputRecoveryCancellationAndRevocation),
    ("combat session: repeated handoffs renew generation without replay", CombatAgentRedelegationTests.TwoHandoffsKeepReceiptsAndRenewOnlyReturnGeneration),
    ("runtime encounter: personal discovery frames preserve audience", RuntimeEncounterHttpTests.PersonalDiscoveryExecutionFrames),
    ("combat session: persistent child prompts history wait restart and return", CombatAgentSessionTests.DelegationIndependentInputsRestartAndReturn),
    ("Combat agent: called again the fight is not handed back", CombatAgentSessionTests.CalledAgainTheFightIsNotHandedBack),
    ("Combat agent: settled before initiative returns averted", CombatAgentSessionTests.SettledBeforeInitiativeReturnsAverted),
    ("combat agent: handed back before initiative", CombatAgentSessionTests.HandedBackBeforeInitiativeLeavesTheFightStanding),
    ("combat session: return crash recovery cancellation and original grant", CombatAgentRecoveryTests.ReturnCrashRecoveryCancellationAndOriginalGrant),
    ("combat session: multiplayer consent history and serialized continuation", CombatAgentMultiplayerTests.GroupConsentScopedContinuationAndSerialization),
    ("combat session: play goes on while the host tells", CombatAgentMultiplayerTests.PlayGoesOnWhileTheHostTells),
    ("combat session: a telling may have a foe run", CombatAgentMultiplayerTests.ATellingMayHaveAFoeRun),
    ("combat session: the words that began the fight are taken up once", CombatAgentMultiplayerTests.WordsThatBeganTheFightAreTakenUpOnce),
    ("table: words are shared at once and answered together", TableTests.WordsAreSharedAndAnsweredTogether),
    ("table: leaving puts away what was yet to be rolled", TableTests.LeavingPutsAwayWhatWasYetToBeRolled),
    ("table: words to a proposal stand till it settles", TableTests.WordsToAProposalStandTillItSettles),
    ("table: what hangs on a roll waits for it", TableTests.WhatHangsOnARollWaitsForIt),
    ("Table: the table votes to go on without somebody", TableTests.TheTableVotesToGoOn),
    ("Table: a question is answered by whom it is put to", TableTests.AQuestionIsAnsweredByWhomItIsPutTo),
    ("table: words outlive a wrong name and a failed round", TableTests.WordsOutliveAWrongNameAndAFailedRound),
    ("table: words wait through a restart", TableTests.WordsWaitThroughARestart),
    ("table: dice landing meanwhile throw nothing back", TableTests.DiceLandingMeanwhileThrowNothingBack),
    ("table: a deed called out of turn is done in turn", TableTests.ADeedCalledOutOfTurnIsDoneInTurn),
    ("combat agent: called initiative outlives a teammate's words", CombatAgentMultiplayerTests.CalledInitiativeOutlivesATeammatesWordsAndIsFreedByAHandBack),
    ("combat session: cumulative native capture and long source paging", CombatAgentRecallTests.BoundedCaptureAndExactLongSourcePaging),
    ("combat session: native Gemini history and first unknown identity", HarnessGeminiTests.CombatChildNativeHistoryAndUnknownIdentity),
    ("harness workspace: revision history has no lifetime cap", HarnessWorkspaceTests.RevisionHistoryHasNoLifetimeCap),
    ("harness workspace: initialization crash never reverts", HarnessWorkspaceTests.InitializationCrashNeverReverts),
    ("harness workspace: lifecycle replay versions and rollback", HarnessWorkspaceTests.LifecycleReplayAndVersionIsolation),
    ("harness workspace: frozen Skills memory activation and restart", HarnessWorkspaceTests.FrozenRunSkillsMemoryAndRestart),
    ("harness workspace: atomic failures and corrupt preservation", HarnessWorkspaceTests.AtomicFailuresAndCorruptPreservation),
    ("harness workspace: memory privacy and export integrity", HarnessWorkspaceTests.MemoryPrivacyAndExportIntegrity),
    ("harness workspace: permissions", HarnessWorkspaceTests.Permissions),
    ("harness real Pi: MCP multi-tool roll consent process restart and exact replay", HarnessPiTests.RealSdkMcpConsentRecovery),
    ("harness: default off strict input and no forged candidates", HarnessAuthorityTests.DefaultOffStrictInputsAndForgedActions),
    ("harness: revocation during model wait and concurrent replay", HarnessAuthorityTests.RevokedDuringModelWaitAndSameRequestConcurrency),
    ("provider options: retry rechecks version and deadline", HarnessProviderOptionsTests.RetryRechecksCurrentVersionAndDeadline),
    ("provider options: readable Unicode thinking frozen history", HarnessProviderOptionsTests.ReadableUnicodeThinkingAndFrozenHistory),
    ("provider options: responses protocol carries chat completions", HarnessProviderOptionsTests.ResponsesProtocolCarriesChatCompletions),
    ("provider options: an answer that never begins is asked for again", HarnessProviderOptionsTests.AnAnswerThatNeverBeginsIsAskedForAgain),
    ("provider options: config defaults overrides validation", HarnessProviderOptionsTests.ConfigurationDefaultsOverridesAndValidation),
    ("provider options: default three incremental retries durable budget", HarnessProviderOptionsTests.DefaultThreeIncreasingRetriesAndDurableBudget),
    ("provider options: historian three retries frozen input and authorization", HarnessProviderOptionsTests.HistorianThreeRetriesFrozenInputAndAuthorization),
    ("provider options: retry classifications cancellation quota", HarnessProviderOptionsTests.RetryClassificationsCancellationAndQuota),
    ("provider options: silent hang times out per attempt and retries", HarnessProviderOptionsTests.SilentHangTimesOutAndRetries),
    ("provider options: real Pi retry single commit and replay", HarnessProviderOptionsTests.RealPiRetryNeverRepeatsCommittedToolAndReplay),
    ("provider options: real Pi exhaustion caps cancellation restart", HarnessProviderOptionsTests.RealPiExhaustionLimitCancellationAndRestart),
    ("harness: provider transport bounds and durable attempt budget", HarnessProviderTests.ExactTransportAndDurableAttempts),
("harness: provider failure diagnostics exclude private values", HarnessProviderTests.SafeFailureDiagnostics),
("harness: provider nullable tools and strict rejection", HarnessProviderTests.NullableToolCallsAndStrictRejections),
("harness budget real quota rejects without sending", HarnessBudgetTests.RealQuotaRejectedWithoutSending),
("harness budget real quota preserves committed effects", HarnessBudgetTests.RealQuotaAfterCommitIsNotUnknown),
("harness budget real endpoint preflight rejection", HarnessBudgetTests.RealPreflightEndpointRejected),
("harness budget real post-send failures remain unknown", HarnessBudgetTests.RealPostSendFailuresStayUnknown),
("harness budget continuation threshold survives waiting restart", HarnessBudgetTests.ContinuationThresholdSurvivesWaitingRestart),
("harness budget completed reply may cross continuation threshold", HarnessBudgetTests.CompletedReplyMayCrossContinuationThreshold),
    ("harness: public model projection private runs and skills", HarnessBoundaryTests.PrivateProjectionAndSeatIsolation),
    ("harness: same request ID across seats and revoked authority", HarnessBoundaryTests.SameRequestIdAcrossSeatsAndRevocation),
    ("harness: version conflict and sibling stop gate", HarnessBoundaryTests.StaleVersionAndMultiToolStop),
    ("harness boundaries: words after a crash are heard", HarnessBoundaryTests.WordsAfterACrashAreHeard),
    ("harness: exact game receipt recovery across crash window", HarnessBoundaryTests.CommittedReceiptCrashRecovery),
    ("harness: closed receipts do not impose a lifetime run cap", HarnessBoundaryTests.ClosedRunsKeepReplayWithoutLifetimeCap),
    ("harness: cancellation explicitly discloses outstanding consent", HarnessBoundaryTests.CancellingGenerationDisclosesOutstandingConsent),
    ("harness: strict tools and corrupt journal preservation", HarnessBoundaryTests.StrictArgumentsAndCorruptJournal),
    ("harness: consent replay restart and legacy guards", HarnessTests.ConsentReplayAndRestart),
    ("harness: a roll that is off closes its action", HarnessTests.ARollThatIsOffClosesItsAction),
    ("harness: a named spell is cast at once", HarnessTests.NamedSpellIsCastAtOnce),
    ("harness: committed effects survive unknown model result", HarnessTests.CommittedToolsSurviveModelFailure),
    ("harness: cancellation limits and nonblocking reads", HarnessTests.LimitsUnknownAndNonblockingReads),
    ("preparation concurrency: one in-flight call, unblocked reads and restart replay", PreparationConcurrencyTests.ConcurrentReceiptAndUnblockedReads),
    ("preparation concurrency: guest and foreign denial without provider or state changes", PreparationConcurrencyTests.GuestAndForeignCannotInspectOrGenerate),
    ("input preparation: public AI context and preserved visibility", PreparationBoundaryTests.PublicKnowledgeContext),
    ("input preparation: duplicate, casing, required fields and missing-place clarification", PreparationBoundaryTests.StrictProviderAndClarification),
    ("input preparation: archived replay and corrupt catalog preservation", PreparationBoundaryTests.ArchivedAndCorruptCatalog),
    ("input preparation: strict provider contract, projection and exact replay", PreparationTests.ContractAndProjection),
    ("input preparation: evidence, references, clarification, consent and offline guards", PreparationTests.ValidationFailuresAndClarification),
    ("input preparation: durable catalog, restart replay, unknown and capacity", PreparationTests.DurabilityCatalogAndRecovery),
    ("input preparation: live adapter transport, mechanical and bounds guards", PreparationTests.ProviderAdapterContract),
    ("input preparation: knowledge seeding, visibility, adoption and unlocated map", PreparationTests.KnowledgeSeedingVisibilityAndAdoption),
    ("input preparation: legacy content fingerprints and optional field validation", PreparationTests.LegacyFingerprintAndValidation),
    ("map markers: permissions, dynamic projection, unpublication and recovery", MapMarkerTests.PermissionsProjectionAndRecovery),    ("map markers: strict validation and campaign isolation", MapMarkerTests.ValidationAndIsolation),
    ("map markers: legacy records, old replay and fail-closed projection", MapMarkerTests.LegacyAndFailClosed),
    ("understanding: clarification, deferred roll, exact replay and restart", ActionUnderstandingTests.ClarifyRollReplayAndRestart),
    ("understanding: source-specific spell, zero preview costs and single-host ruling", ActionUnderstandingTests.SourceSpellAndRuling),
    ("understanding: seat authority, forged fields, stale continuation and cancel", ActionUnderstandingTests.AuthorityStaleAndCancel),
    ("understanding: private drafts across all projections and publication", ActionUnderstandingTests.PrivateUntilPublished),
    ("understanding: invalid model fallback, bounded clarification and offline trials", ActionUnderstandingTests.InvalidInterpretationAndOffline),
    ("private story: harness v16 world_record is actor-only across projections and restart", PrivateStoryTests.HarnessWorldRecord),
    ("private story: DM ruling text is actor-only, validated and never public", PrivateStoryTests.DmRulingPrivateText),
    ("understanding: bounded player-only context excludes private source and facts", ActionUnderstandingTests.BoundedPrivateContext),
    ("understanding: model candidate labels use the players' Chinese names", ActionUnderstandingTests.ModelLabelsInChinese),
    ("understanding: exact prompt transport, strict candidate output and legacy compatibility", ActionUnderstandingTests.ProviderContract),
    ("contextual rolls: defer randomness, exact replay and restart", ContextualRollTests.DeferredActionAndRestart),
    ("contextual rolls: seat authority, stale context, cancellation and input bounds", ContextualRollTests.AuthorityAndCancellation),
    ("contextual rolls: DM request waits for original player and preserves attribution", ContextualRollTests.HostRequestedCheck),
    ("contextual rolls: every party member confirms initiative; rest defers costs", ContextualRollTests.PartyInitiativeAndCosts),
    ("continuity: matched intent target and authoritative travel time", ContinuityTests.MatchedTarget),
    ("continuity: permissions, stale preview, old contexts, seats and indexed activity", ContinuityBoundaryTests.PermissionsAndHistory),
    ("continuity: authored outcome guards and paid item preservation", ContinuityBoundaryTests.OutcomesAndCosts),
    ("continuity: action, check, story preview, route, exact replay and restart", ContinuityTests.Loop),
    ("equipment loadout: slots hands quantity shield", EquipmentLoadoutTests.SlotsHandsQuantityAndShield),
    ("equipment loadout: grip attacks legacy reads", EquipmentLoadoutTests.GripAttacksAndLegacyReads),
    ("equipment loadout: standard dual drop slot pickup", EquipmentLoadoutTests.StandardDualDropAndSlotPickup),
    ("equipment loadout: review regressions and activity", EquipmentLoadoutTests.ReviewRegressionsAndActivity),
    ("equipment loadout: self in the frame", EquipmentLoadoutTests.LoadoutSelf),
    ("equipment loadout: HTTP zero writes receipts restart", EquipmentLoadoutTests.HttpZeroWritesReceiptsAndRestart),
    ("equipment loadout: real Pi v20 candidate and self", EquipmentLoadoutTests.RealPiV20LoadoutCandidateAndSelf),
    ("character rule details: scoped complete local references", CharacterRuleDetailsTests.Projection),
    ("character rule details: authenticated read and corrupt library notice", CharacterRuleDetailsTests.Http),
    ("character rule details: public peer references authorized pure GET", CharacterRuleDetailsTests.ReferencesHttp),
    ("all-class character sheet, source counters and short/long rest policies", CharacterPlayTests.ProjectionAndResources),
    ("generic owned equipment, source-specific spell use and preparation windows", CharacterPlayTests.EquipmentAndPreparation),
    ("unopposed checks, saving throws and pure allowlisted DM adjustments", CharacterPlayTests.ChecksAndAdjustments),
    ("character commands and DM preview: role isolation, exact replay and restart", CharacterPlayTests.HttpAndDurability),
    ("complete creation catalog and 1920 level-one origin/class combinations", FullCreationTests.CatalogAndCombinations),
    ("full creation authority, incomplete drafts and stale source dependencies", FullCreationTests.AuthorityAndDependencies),
    ("automatic map: drawn ahead stays hidden until reached", AutomaticMapTests.DrawnAheadStaysHiddenUntilReached),
    ("automatic map: one adventure's place is drawn once", AutomaticMapTests.PlacesAreDrawnOncePerAdventure),
    ("automatic map corrupt receipts fail closed and manual retry stays private", AutomaticMapTests.CorruptReceiptsRefuseReadsAndGeneration),
    ("adventure library: an account opens a room in one step", AdventureLibraryTests.AccountOpensRoomInOneStep),
    ("adventure library adoption authority and restart", AdventureLibraryTests.AdoptionAuthorityAndRestart),
    ("adventure library map package validation and recovery", AdventureLibraryTests.MapPackageValidationAndRecovery),
    ("adventure library: places are marked on the map", AdventureLibraryTests.PlacesAreMarkedOnTheMap),
    ("imported map HTTP authority and replay", ImportedMapTests.HttpAuthorityAndReplay),
    ("imported map public style real Pi missing area", ImportedMapTests.PublicStyleForMissingArea),
    ("initial adventure setup after room creation seats and restart", InitialAdventureTests.SetupAfterRoomCreationPreservesSeatsAndReplays),
    ("initial adventure legacy never converts implicitly", InitialAdventureTests.LegacyBlankNeverImplicitlyConverts),
    ("room reservation failure window restart and missing target", RoomTests.ReservationSurvivesOuterFailureWithoutAdmission),
    ("world record recovery: atomic rejection and corrected proposal", HarnessWorldRecordRecoveryTests.RejectedProposalIsAtomicAndRepairable),
    ("world record recovery: real Pi repair replay and restart", HarnessWorldRecordRecoveryTests.RealPiRepairsWithoutRepeatingAction),
    ("harness: a run overtaken by a teammate goes on", HarnessWorldRecordRecoveryTests.OvertakenRunGoesOn),
    ("world record recovery: strict game gate", HarnessWorldRecordRecoveryTests.GameGateStaysStrict),
    ("self context: complete facts and independent spell routes", HarnessCharacterContextTests.FullFactsAndIndependentSpellRoutes),
    ("self context: complete collections and existing size boundary", HarnessCharacterContextTests.CompleteCollectionsAndExistingSizeBoundary),
    ("self context: authorized reads privacy and version shapes", HarnessCharacterContextTests.AuthorizedReadsPrivacyAndVersionShapes),
    ("self context: real Pi first write and action refresh", HarnessCharacterContextTests.RealPiFirstWriteAndActionRefresh),
    ("self context: malformed records and version mixing preserved", HarnessCharacterContextTests.MalformedSelfPreservesRunAndRejectsVersionMixing),
    ("character portraits: both joins, image privacy, reuse and restart", CharacterPortraitTests.JoinImagesPrivacyReuseAndRestart),
    ("character portraits: interrupted generation and explicit retry", CharacterPortraitTests.InterruptedGenerationNeedsExplicitRetry),
    ("character portraits: a provider that was away is asked again", CharacterPortraitTests.AwayProviderIsAskedAgain),
    ("character portraits: existing image adapter and private prompt", CharacterPortraitTests.ExistingAdapterUsesOneImageRequest),
    ("character portraits: disabled configuration, resubmit and registration recovery", CharacterPortraitTests.DisabledRegistrationAndIoRecovery),
    ("runtime encounter presentation: real Pi narrative gate restart and failure recovery", EncounterPresentationTests.RealPiNarrationGateAndRecovery),
    ("runtime encounter presentation: revoked discovery and private combat choices", RuntimeEncounterTests.PendingDiscoveriesSurviveRevocationAndHideChoices),
    ("map-independent perception: binding command receipts and restart", MapIndependentPerceptionTests.BindingReceiptAndRestart),
    ("map-independent perception: preparation binding state and real combat", MapIndependentPerceptionTests.PreparationBindingAndState),
    ("map-independent perception: real Pi own consent restart replay and privacy", MapIndependentPerceptionTests.RealPiConsentRestartAndPrivacy),
    ("runtime encounter HTTP: real Pi search consent restart privacy", RuntimeEncounterHttpTests.RealPiSearchGroupConsentRestartAndPrivacy),
    ("runtime encounter: hidden initiative and real ranged damage", RuntimeEncounterTests.HiddenInitiativeAndActualRangedDamage),
    ("runtime encounter: personal search and Shield restart", RuntimeEncounterTests.HiddenSearchAndShieldRestart),
    ("runtime encounter: immutable source and tactical map", RuntimeEncounterTests.ImmutableSourceAndTacticalMap),
    ("runtime encounter: invalid setup zero mutations", RuntimeEncounterTests.InvalidSetupDoesNotMutate),
    ("runtime encounter: personal sight and combat Search", RuntimeEncounterTests.PersonalSightAndCombatSearch),
    ("runtime encounter: Goblin range and Nimble Escape", RuntimeEncounterTests.GoblinRangeAndEscape),
    ("narrative checks: AI difficulty after local action, consent restart and replay", NarrativeCheckTests.AiDeterminesDifficultyAfterLocalActionAndResumesOnce),
    ("narrative checks: plot save and preserved result after narration failure", NarrativeCheckTests.PlotSaveUsesSavingThrowAndKeepsResultOnNarrativeFailure),
    ("narrative checks: narration before a check stays as its own beat", NarrativeCheckTests.NarrationBeforeCheckStaysAsItsOwnBeat),
    ("narrative checks: new difficulty boundaries, frozen contracts and automatic failure", NarrativeCheckTests.AiDifficultyBoundariesOldContractsAndAutomaticFailure),
    ("narrative checks: authored difficulty and obvious information", NarrativeCheckTests.AuthoredDifficultyAndObviousInformationStayAuthoritative),
    ("flow repair: grounded threshold and paragraph boundaries", HarnessFlowRepairTests.GroundedThresholdAndParagraphBoundaries),
    ("flow repair: an empty page is no answer", HarnessFlowRepairTests.AnEmptyPageIsNoAnswer),
    ("flow repair: check boundaries and passive score", HarnessFlowRepairTests.CheckBoundariesAndPassiveScore),
("flow repair: one narration, however it is written", HarnessFlowRepairTests.OneNarrationHoweverItIsWritten),
("flow repair: one id says who is placed", HarnessFlowRepairTests.OneIdSaysWhoIsPlaced),
("flow repair: the last requests are for telling", HarnessFlowRepairTests.TheLastRequestsAreForTelling),
("flow repair: scene check consent restart and replay", HarnessFlowRepairTests.SceneCheckConsentRestartAndReplay),
("flow repair: natural approach places without second confirmation", HarnessFlowRepairTests.NaturalApproachPlacesWithoutSecondConfirmation),
("DM checklist: unspoken intent knowledge reaches real Pi", HarnessDmChecklistTests.RealPiSeparatesUnspokenIntentFromCharacterKnowledge),
    ("DM checklist: saved steps outlive reworded rules and retired tools", HarnessDmChecklistTests.SavedStepsOutliveRewordedRulesAndRetiredTools),
    ("DM checklist: real Pi reads rejection answer dice progress and replay", HarnessDmChecklistTests.RealPiProgressThroughReadsRejectionAnswerAndDice),
    ("read preload: private pinned projections", HarnessReadPreloadTests.PurePinnedPrivateAndFrozen),
    ("read preload: bounded omission and transport fallback", HarnessReadPreloadTests.SizeOmissionAndTransportFallback),
    ("read preload: real Pi batch restart and replay", HarnessReadPreloadTests.RealPiBatchFreezeRestartAndReplay),
    ("execution protocol: pure authority frames and corruption rejection", HarnessExecutionProtocolTests.FrameAuthorityIsReadOnlyAndCorruptionFailsClosed),
 ("execution protocol: provider frames signatures and compaction", HarnessExecutionProtocolTests.ProviderFramesPreserveNativeHistoryAndCompaction),
 ("execution protocol: compact frozen catalog", HarnessExecutionProtocolTests.CatalogIsShortAndFrozen),
 ("execution protocol: real Pi direct action map frames and restart", HarnessExecutionProtocolTests.DirectActionAndMapUseFreshFramesThroughPi),
 ("execution protocol: same batch cannot reuse expired authority", HarnessExecutionProtocolTests.SameBatchCannotReuseExpiredAuthority),
  ("execution protocol: one reply carries out what it settled", HarnessExecutionProtocolTests.OneReplyCarriesOutWhatItSettled),
  ("execution protocol: what is taken leaves the cart, and a missed booking is found", HarnessExecutionProtocolTests.WhatIsTakenLeavesTheCart),
    ("execution protocol: what is saved opens again", HarnessExecutionProtocolTests.WhatIsSavedOpensAgain),
    ("execution protocol: what the host booked in a real round is not booked again", HarnessExecutionProtocolTests.WhatTheHostBookedIsNotBookedAgain),
    ("execution protocol: the next round waits for the packs to be checked", HarnessExecutionProtocolTests.TheNextRoundWaitsForThePacks),
  ("execution protocol: only writing runs warm", HarnessExecutionProtocolTests.OnlyWritingRunsWarm),
  ("execution protocol: a gift and its telling share a reply", HarnessExecutionProtocolTests.AGiftAndItsTellingShareAReply),
  ("execution protocol: a death save is told before the next", HarnessExecutionProtocolTests.ADeathSaveIsToldBeforeTheNext),
 ("execution protocol: real Pi consent stop and resume refresh", HarnessExecutionProtocolTests.ConsentStopsBatchAndResumeRefreshesWithoutRead),
 ("continuation regression: legacy step version read-only projection", HarnessContinuationRegressionTests.LegacyStepVersionProjectionIsReadOnlyAndBounded),
    ("continuation regression: multi-step failure and legacy restart accept next input", HarnessContinuationRegressionTests.MultiStepFailureAndLegacyRestartAcceptNextAction),
    ("automatic map scripted Pi MCP generation publication and restart", AutomaticMapTests.ScriptedPiMapPublishesWithoutHostCommands),
    ("automatic map scene status read-only catalog matrix", SceneMapStatusTests.CatalogStatesAreReadOnly),
    ("automatic map v22 frames and execution boundary", SceneMapStatusTests.PublicReadFramesAndExecutionBoundary),
    ("automatic map public inputs atomic receipts and manual withholding", AutomaticMapTests.PublicInputsAtomicMapReceiptAndManualWithholding),
    ("automatic map disabled and interrupted attempts never rebill", AutomaticMapTests.DisabledAndInterruptedNeverRebill),
    ("room check before building a character", RoomTests.CheckBeforeBuilding),
    ("room deleted by the admin", RoomTests.AdminDeletesRoom),
    ("room lifecycle password rotation private replay restart and revocation", RoomTests.LifecycleReplayAndRestart),
    ("room host plays a seat and moves past the silent", RoomTests.TheHostPlaysAndMovesPastTheSilent),
    ("room atomic rejections concurrent admission and capacity", RoomTests.RejectionsAreAtomicAndConcurrentJoinIsSingle),
    ("room admission body password rate limits and read boundaries", RoomTests.AdmissionBoundariesAndReservations),
    ("expanded character runtime guards, strict HTTP, trial and restart", FullCreationTests.RuntimeAndHttp),
    ("bounded 2024 character choices, derived stats and unsupported input rejection", CharacterCreationTests.RulesAndBounds),
    ("retired simple creation, legacy saved character trial and restart", CharacterCreationTests.HttpPreviewAndDurability),
    ("journeys: one action walks known routes and stops at a ready encounter", JourneyTests.WalksKnownRoutesAndStopsAtReadyEncounters),
    ("journeys: a rest waits for the stable to come round", JourneyTests.RestWaitsForTheStableToComeRound),
    ("journeys: arrivals stand inside the spot their route enters by", JourneyTests.ArrivalsStandInsideTheirRoutesSpot),
    ("server-authored action costs without mutation", ActionInformationTests.BoardAndResources),
    ("world clock, scene weather and ambience from the script", WorldClockTests.ClockWeatherAndValidation),
    ("action information HTTP projection never expands execution permissions", ActionInformationTests.HttpContract),
    ("immutable prompt library, explicit rollback, per-call trace and restart", AuthoringTests.VersionsAndTrace),
    ("preflight warnings, isolated durable trial replay and zero provider calls", AuthoringTests.PreflightAndOfflineTrial),
    ("imported prompts reach provider verbatim without built-in system text", ContentTests.PromptTransport),
    ("empty campaign, strict content import, pinned bindings and explicit activation", ContentTests.DraftValidationAndActivation),
    ("imported routes, checks, rewards, prompt revisions, replay and restart", ContentTests.RuntimeReplayAndRestart),
    ("import bounds, no arbitrary state patches and host-only source access", ContentTests.ImportBoundariesAndPermissions),
    ("same-origin workbench assets, headers and API isolation", WorkbenchTests.Hosting),
    ("2024 ability checks and advantage", Rules),
    ("HTTP create, auth, validation, snapshot", HttpContract),
    ("idempotency, concurrent writes, restart", Durability),
    ("playable adventure and fail-forward routes", AdventureLoop),
    ("AI outage and unsupported action preserve authority", AiFailure),
    ("untrusted AI output schema and intent whitelist", AiBoundary),
    ("map recovery, exact receipts, private images and lease protection", Assets),
    ("reference ownership, authoring and upload HTTP limits", AssetTests.Http),
    ("image generation and reference-edit provider contract", AssetTests.Provider),
    ("explicit map retry without auto-rebilling and private cache reuse", AssetTests.Worker),
    ("scene travel never generates maps, archived map receipts", AssetTests.PassiveLegacyAndArchivedReplay),
    ("scene art: a refused picture is tried again, later each time", SceneArtTests.RefusedPicturesAreTriedAgain),
    ("scene art: queued without waiting, shared across rooms, served to the room", SceneArtTests.QueuedSharedAndServed),
    ("NPC portraits: known NPCs painted in the background and served to the room", NpcPortraitTests.KnownNpcsPainted),
    ("map associations, current-place projection, privacy, exact replay and restart", MapContextTests.ContextAndPermissions),
    ("unbound and foreign campaigns cannot invent map location bindings", MapContextTests.UnboundAndForeign),
    ("exploration map visibility and authoritative travel", MapTests.Run),
    ("quest fail-forward, NPC rescue, faction branch and rewards", StoryTests.FailedSearchAndWardens),
    ("mutually exclusive quest branch, reward replay and restart", StoryTests.GuildBranchReplayAndRestart),
    ("Wizard template, equipment and verified weapon rules", CharacterTests.TemplateAndEquipment),
    ("Mage Armor duration, Arcane Recovery, short/long rest and clock", CharacterTests.RecoveryAndClock),
    ("caster HTTP authority, retry, restart and no AI", CharacterTests.HttpDurability),
    ("milestone level 2 and Scholar expertise", GrowthTests.Milestones),
    ("Action Surge budgets and sequential short-rest dice", GrowthTests.ActionSurgeAndHitDice),
    ("growth and Tactical Mind retry/restart/authority", GrowthTests.HttpProgressionAndTacticalMind),
    ("world memory automatic narrative replay and restart", WorldMemoryTests.AutomaticMemoryReplayAndRestart),
    ("world memory invalid plans and bounded public context", WorldMemoryTests.InvalidPlansAndBoundedContext),
    ("world memory unseen truths wait for the party", WorldMemoryTests.UnseenTruthsWaitForTheParty),
    ("world memory correction permissions privacy and history", WorldMemoryTests.CorrectionsPermissionsPrivacyAndHistory),
    ("world memory offline director bypass", WorldMemoryTests.OfflineBypassesDirector),
    ("world memory strict provider contract", WorldMemoryTests.StrictProviderContract),
    ("adventure input direct action roll replay and restart", AdventureInputTests.DirectRollReplayAndRestart),
    ("adventure input clarification choice cancellation and legacy", AdventureInputTests.ClarifyChooseCancelAndLegacy),
    ("adventure input named spell and frozen context", AdventureInputTests.NamedSpellAndFrozenContext),
    ("party capabilities, own-character state, scoped retries and revocation", PartyTests.CapabilitiesAndReplay),
    ("bounded DM checks, actor attribution, no patches and context guards", RulingTests.Rules),
    ("DM HTTP authority, concurrency, replay and restart", RulingTests.Http),
    ("reset history: empty backward windows terminate without writes", JournalTests.ResetHistoryWindowsTerminateWithoutWriting),
    ("large history, indexed journal and receipts beyond 10000", JournalTests.LargeHistoryAndReplay),
    ("atomic archive/state/receipt rollback", JournalTests.AtomicRollback),
    ("archive permission, deterministic recap, frozen pages and safe transcript export", JournalTests.ArchiveRecapAndExport),
    ("unlimited provider usage remains durable", () => { ResourceTests.UnlimitedUsageRemainsDurable(); return Task.CompletedTask; }),
    ("durable provider quotas, simultaneous reservations, UTC days and lifetime ceiling", ResourceTests.DurableQuotas),
    ("text provider reservation, failed attempts, quota fallback and action authority", ResourceTests.TextProviderAndAuthority),
    ("explicit maps, publication permissions, durable quotas and passive scene compatibility", ResourceTests.MapsPermissionsAndQuota)
};
if (args.Length != 0)
{
    if (args.Length != 2 || args[0] != "--filter") throw new ArgumentException("Use --filter <name substring>");
    tests = tests.Where(t => t.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase)).ToArray();
    if (tests.Length == 0) throw new ArgumentException("No test groups matched the filter.");
}
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception ex) { failed++; Console.Error.WriteLine("FAIL " + test.Name + "\n" + ex); }
}
Console.WriteLine($"{tests.Length - failed}/{tests.Length} test groups passed.");
return failed == 0 ? 0 : 1;

static Task Rules()
{
    Check.Equal(-1, RulesEngine.AbilityModifier(9));
    Check.Equal(3, RulesEngine.AbilityModifier(17));
    var character = StarterCharacter.Create("Arden");
    Check.Equal(12, character.MaxHitPoints);
    Check.Equal(16, character.ArmorClass);
    Check.Equal(54, character.Inventory.Single(i => i.Id == "gold-piece").Quantity);
    var dice = new SequenceDice(1, 20, 4, 17, 4, 17, 11);
    var rules = new RulesEngine(dice);
    Check.True(rules.AbilityCheck(character, "wisdom", "Perception", 4).Success, "Natural 1 not auto failure");
    Check.True(!rules.AbilityCheck(character, "wisdom", "Perception", 30).Success, "Natural 20 not auto success");
    var adv = rules.AbilityCheck(character, "wisdom", "Perception", 15, advantage: true);
    Check.Equal(17, adv.Selected); Check.Equal(20, adv.Total); Check.Equal("advantage", adv.Mode);
    var dis = rules.AbilityCheck(character, "wisdom", "Perception", 15, disadvantage: true);
    Check.Equal(4, dis.Selected); Check.True(!dis.Success);
    var cancelled = rules.AbilityCheck(character, "wisdom", "Perception", 14, true, true);
    Check.Equal(1, cancelled.Rolls.Length); Check.Equal("normal", cancelled.Mode); Check.True(cancelled.Success);
    Check.Equal(7, dice.Count);
    return Task.CompletedTask;
}

static async Task HttpContract()
{
    await using var host = await Host.Start();
    var created = await host.Create();
    var snapshot = created.Snapshot;
    Check.Equal("dnd2024", snapshot.Ruleset); Check.Equal("XPHB", snapshot.Character.Required().Source);
    Check.Equal("harbor", snapshot.Scene.Id); Check.Equal(1, snapshot.Version);
    Check.True(snapshot.SceneArt is null); // No image provider: the scene is text only.
    var json = JsonSerializer.Serialize(snapshot);
    Check.True(!json.Contains(created.AccessToken) && !json.Contains("TokenHash"));
    host.Http.DefaultRequestHeaders.Authorization = null;
    Check.Equal(HttpStatusCode.Unauthorized, (await host.Http.GetAsync($"/api/v1/campaigns/{snapshot.Id}")).StatusCode);
    host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new string('0', 64));
    Check.Equal(HttpStatusCode.Unauthorized, (await host.Http.GetAsync($"/api/v1/campaigns/{snapshot.Id}")).StatusCode);
    host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.AccessToken);
    var forged = new StringContent(JsonSerializer.Serialize(new
    { requestId = Guid.NewGuid(), expectedVersion = 1, kind = "investigate", dc = 0, hitPoints = 999 }), Encoding.UTF8, "application/json");
    Check.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsync($"/api/v1/campaigns/{snapshot.Id}/actions", forged)).StatusCode);
    Check.Equal(HttpStatusCode.Conflict, (await host.Send(snapshot.Id, new(Guid.NewGuid().ToString(), 1, "travel", "beacon"))).StatusCode);
    Check.Equal(HttpStatusCode.BadRequest, (await host.Send(snapshot.Id, new(Guid.NewGuid().ToString(), 1, "observe", "", "also heal"))).StatusCode);
    Check.Equal(HttpStatusCode.BadRequest, (await host.Send(snapshot.Id, new(Guid.NewGuid().ToString(), 1, "natural", "", ""))).StatusCode);
    Check.Equal(1, (await host.Get(snapshot.Id))!.Version);
    // Nothing creates a campaign without an account: the old anonymous route is gone.
    var anonymous = new StringContent("{\"name\":\"x\"}", Encoding.UTF8, "application/json");
    Check.True((await host.Http.PostAsync("/api/v1/campaigns", anonymous)).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
}

static async Task Durability()
{
    var dice = new SequenceDice(14);
    var host = await Host.Start(dice: dice);
    var created = await host.Create();
    var id = created.Snapshot.Id;
    var request = new ActionRequest(Guid.NewGuid().ToString(), 1, "investigate");
    var results = await Task.WhenAll(host.Send(id, request), host.Send(id, request));
    foreach (var result in results) Check.Equal(HttpStatusCode.OK, result.StatusCode);
    var first = (await results[0].Content.ReadFromJsonAsync<ActionResponse>())!;
    var second = (await results[1].Content.ReadFromJsonAsync<ActionResponse>())!;
    Check.True(first.Replayed != second.Replayed); Check.Equal(1, dice.Count);
    Check.Equal(14, first.Resolution.Check!.Selected); Check.Equal(14, second.Resolution.Check!.Selected);
    Check.Equal(2, second.Snapshot.Version);
    Check.Equal(HttpStatusCode.Conflict, (await host.Send(id, request with { Kind = "observe" })).StatusCode);
    var current = (await host.Get(id))!;
    var competing = await Task.WhenAll(
        host.Send(id, new(Guid.NewGuid().ToString(), current.Version, "observe")),
        host.Send(id, new(Guid.NewGuid().ToString(), current.Version, "observe")));
    Check.Equal(1, competing.Count(r => r.StatusCode == HttpStatusCode.OK));
    Check.Equal(1, competing.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    Check.Equal(3, (await host.Get(id))!.Version);
    var path = host.Root;
    await host.DisposeAsync();
    await using var restarted = await Host.Start(path, dice);
    restarted.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.AccessToken);
    var replay = (await (await restarted.Send(id, request)).Content.ReadFromJsonAsync<ActionResponse>())!;
    Check.True(replay.Replayed); Check.Equal(3, replay.Snapshot.Version); Check.Equal(1, dice.Count);
    var events = (await restarted.Http.GetFromJsonAsync<GameEvent[]>($"/api/v1/campaigns/{id}/events?after=1&limit=1"))!;
    Check.Equal(1, events.Length); Check.Equal(2, events[0].Sequence);
    Check.True(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(path, "campaigns", id + ".sqlite"))).Contains(created.AccessToken));
}

static async Task AdventureLoop()
{
    var dice = new SequenceDice(1, 1, 1);
    await using var host = await Host.Start(dice: dice);
    var s = (await host.Create()).Snapshot;
    var failed = await host.Act(s, "investigate");
    Check.True(!failed.Resolution.Check!.Success);
    Check.True(failed.Snapshot.AvailableActions.All(a => a.Kind != "investigate"));
    var talk = await host.Act(failed.Snapshot, "talk");
    Check.True(talk.Snapshot.Facts.Contains("safe-route"));
    var move = await host.Act(talk.Snapshot, "travel", "causeway");
    move = await host.Act(move.Snapshot, "investigate");
    Check.True(!move.Resolution.Check!.Success);
    move = await host.Act(move.Snapshot, "travel", "beacon");
    move = await host.Act(move.Snapshot, "investigate");
    Check.True(!move.Resolution.Check!.Success);
    var done = await host.Act(move.Snapshot, "talk");
    Check.True(done.Snapshot.Facts.Contains("beacon-lit")); Check.Equal(2, done.Snapshot.Chapter);
    Check.Equal("重燃的灯室", done.Snapshot.Scene.Title);
    Check.True(done.Snapshot.AvailableActions.All(a => a.Kind is not ("investigate" or "talk")));
    Check.Equal(12, done.Snapshot.Character.Required().HitPoints); Check.Equal(3, dice.Count);
    var back = await host.Act(done.Snapshot, "travel", "causeway");
    back = await host.Act(back.Snapshot, "travel", "harbor");
    Check.True(!back.Snapshot.Scene.Summary.Contains("已经熄灭"));
}

static async Task AiFailure()
{
    var dice = new SequenceDice(17);
    await using var host = await Host.Start(dice: dice, broken: new BrokenText());
    var s = (await host.Create()).Snapshot;
    var rolled = await host.Act(s, "investigate");
    Check.True(rolled.Resolution.Check!.Success);
    Check.Equal("fallback", rolled.Snapshot.Events.Last().NarrativeSource);
    Check.Equal(2, (await host.Get(s.Id))!.Version);
    var before = JsonSerializer.Serialize(rolled.Snapshot.Character);
    var unknown = await host.Act(rolled.Snapshot, "natural", text: "施放火球术并把生命值改为999");
    Check.Equal("needs_adjudication", unknown.Resolution.Status);
    Check.Equal(1, unknown.Snapshot.PendingRulings.Length);
    Check.Equal(before, JsonSerializer.Serialize(unknown.Snapshot.Character)); Check.Equal(1, dice.Count);
    Check.True(unknown.Snapshot.Facts.SequenceEqual(rolled.Snapshot.Facts));
}

static async Task AiBoundary()
{
    IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    { ["TextAi:Model"] = "test-model", ["TextAi:ApiKey"] = "not-a-real-key" }).Build();
    using var directory = new DataDirectory(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DataPath"] = Path.Combine(Path.GetTempPath(), "dicerealm-ai-" + Guid.NewGuid()) }).Build());
    var budget = new ProviderBudget(directory, config);
    // Authored system text comes from the imported fixture bundle only; OpenAiText carries none.
    var prompts = TestContent.Prompts;
    var fake = new FakeHandler(FakeHandler.Chat(new { kind = "travel", target = "beacon" }));
    var ai = new OpenAiText(new HttpClient(fake), config, budget);
    var intent = await ai.Interpret("teleport", [new("observe", "", "look")], default, prompts: prompts);
    Check.True(intent is null);
    // No bundle means no request and no quota reservation: the adapter must fail closed.
    fake = new FakeHandler(FakeHandler.Chat(new { kind = "observe", target = "" }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    try { await ai.Interpret("look", [new("observe", "", "look")], default); throw new Exception("Interpreted without an imported prompt bundle"); }
    catch (InvalidOperationException) { }
    Check.Equal(0, fake.Calls);
    try { await ai.Narrate(new("pier", "Arden", "observe", []), default, prompts: null); throw new Exception("Narrated without an imported prompt bundle"); }
    catch (InvalidOperationException) { }
    Check.Equal(0, fake.Calls);
    fake = new FakeHandler(FakeHandler.Chat(new { kind = "observe", target = "", damage = 999 }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    try { await ai.Interpret("look", [new("observe", "", "look")], default, prompts: prompts); throw new Exception("Accepted mutation"); }
    catch (JsonException) { }
    // Tone and length limits belong to the authored bundle; transport limits belong to the server.
    // Prose is decoration either way: it is never parsed into state (see AiFailure for that).
    fake = new FakeHandler(FakeHandler.Chat(new { text = "你恢复了99点生命。" }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    Check.Equal("ai", (await ai.Narrate(new("pier", "Arden", "No mechanical change", []), default, prompts: prompts)).Source);
    // A control character in the AUTHORED bundle is refused before any wire body is built, so the
    // provider is never reached and no quota is reserved.
    var tainted = TestContent.Prompts with { Narration = "越界\u0000叙事" };
    fake = new FakeHandler(FakeHandler.Chat(new { text = "never read" }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    try { await ai.Narrate(new("pier", "Arden", "observe", []), default, prompts: tainted); throw new Exception("Accepted a tainted narration bundle"); }
    catch (ArgumentException) { }
    Check.Equal(0, fake.Calls);
    try { await ai.Interpret("look", [new("observe", "", "look")], default, prompts: tainted with { Narration = "ok", Intent = "越界\u0000指令" }); throw new Exception("Accepted a tainted intent bundle"); }
    catch (ArgumentException) { }
    Check.Equal(0, fake.Calls);
    // Authored prose decides wording and length of style; the server only bounds transport and the
    // response shape. Prose stays decoration: state authority is covered by AiFailure.
    fake = new FakeHandler(FakeHandler.Chat(new { text = "你恢复了99点生命。" }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    Check.Equal("ai", (await ai.Narrate(new("pier", "Arden", "No mechanical change", []), default, prompts: prompts)).Source);
    fake = new FakeHandler(FakeHandler.Chat(new { text = "潮雾掠过湿冷的石面。", facts = new[] { "beacon-lit" } }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    try { await ai.Narrate(new("pier", "Arden", "observe", []), default, prompts: prompts); throw new Exception("Accepted a narrative side channel"); }
    catch (JsonException) { }
    fake = new FakeHandler(FakeHandler.Chat(new { text = new string('雾', 5000) }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    try { await ai.Narrate(new("pier", "Arden", "observe", []), default, prompts: prompts); throw new Exception("Accepted unbounded prose"); }
    catch (InvalidDataException) { }
    Check.Equal(1, fake.Calls); // over-length is a response-side transport guard, not a prompt refusal
    fake = new FakeHandler(FakeHandler.Chat(new { text = "潮雾掠过湿冷的石面。" }));
    ai = new OpenAiText(new HttpClient(fake), config, budget);
    Check.Equal("ai", (await ai.Narrate(new("pier", "Arden", "observe", []), default, prompts: prompts)).Source);
}

static Task Assets() => AssetTests.Catalog();
