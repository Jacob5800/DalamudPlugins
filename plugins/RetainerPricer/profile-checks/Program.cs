using System.Text.Json;
using RetainerPricer;

var checks = 0;
Check(BitConverter.GetBytes(CutsceneSkipState.FirstOriginal).SequenceEqual(new byte[] { 0x75, 0x39 }) &&
    BitConverter.GetBytes(CutsceneSkipState.SecondOriginal).SequenceEqual(new byte[] { 0x74, 0x18 }), "cutscene skip restores the game's own bytes");
Check(CutsceneSkipState.From(0x3975, 0x1874) == CutsceneSkipState.Kind.Original && CutsceneSkipState.From(0x9090, 0x9090) == CutsceneSkipState.Kind.Skipping &&
    CutsceneSkipState.From(0x9090, 0x1874) == CutsceneSkipState.Kind.Unknown && CutsceneSkipState.From(0, 0) == CutsceneSkipState.Kind.Unknown, "cutscene skip only changes code it recognizes");
{
    var worlds = new[] { "Kraken", "Omega", "Raiden", "Alpha" }.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
    foreach (var (text, expected) in new (string, string?)[]
    {
        ("Dynamis, Kraken, Mist, Ward 10, Plot 2", "Kraken Mist W10 P2"),
        ("Come party! Light | Raiden | The Goblet | W3 P45 open now", "Raiden Goblet W3 P45"),
        ("kraken lb w10p2", "Kraken Lavender Beds W10 P2"),
        ("Lavender Beds ward 5 plot 60, Omega", "Omega Lavender Beds W5 P60"),
        ("Shirogane W12 P7", "Raiden Shirogane W12 P7"),
        ("Omega Empyreum Ward 4 Subdivision Apartment 12", "Omega Empyreum W4 Sub A12"),
        ("Omega Empyreum Ward 4 Apartment 12 sub", "Omega Empyreum W4 Sub A12"),
        ("Omega mist w4 apt 12", "Omega Mist W4 A12"),
        ("Omega Mist Ward 4", "Omega Mist W4"),
        ("\uFF2Fmega Mist \uFF37\uFF11\uFF10 P2", "Omega Mist W10 P2"),
        ("Alpha - Lav'Beds - W7 - P33", "Alpha Lavender Beds W7 P33"),
        ("Alpha - Lav\u2019Beds - W7 - P33", "Alpha Lavender Beds W7 P33"),
        ("alpha lavbeds w7 p33", "Alpha Lavender Beds W7 P33"), ("Alpha Lav W7 P33", "Alpha Lavender Beds W7 P33"),
        ("Alpha | Lavender Bed | Ward: 7 | Plot: 33", "Alpha Lavender Beds W7 P33"),
        ("Omega gob w1 p1", "Omega Goblet W1 P1"), ("Omega Emp W2 P3", "Omega Empyreum W2 P3"),
        ("Alpha W7 P33 The Lavender Beds", "Alpha Lavender Beds W7 P33"), ("Ward 4 Apartment 12 Mist (Omega)", "Omega Mist W4 A12"),
        ("w7 p33 mister", null), ("lava w7 p33", null), ("goblin w7 p33", null), ("i was 7 emp", null), ("emp w7p333", null),
        ("Mist W31 P2", null), ("Mist W10 P61", null), ("Mist W0 P1", null), ("the mist was 10 yalms wide", null),
        ("lets go mist", null), ("Ward 10 Plot 2", null), ("optimist w10 p2", null), ("", null)
    })
    {
        var found = HouseAddress.Find(text, worlds, "Raiden");
        Check(found == expected, $"house address in \"{text}\": {found}");
        if (found is not null) Check(HouseAddress.FromLink($"{text} {HouseAddress.Link(found)}", worlds) == found &&
            HouseAddress.FromLink(HouseAddress.Link(found), worlds) == found, $"link for {found} reads back the same");
    }
    Check(HouseAddress.Find("Mist W10 P2", worlds, "") is null && HouseAddress.FromLink("Omega Mist W1 P1", worlds) is null &&
        !new PluginConfig().LinkHouseAddresses && new PluginConfig().ConfirmHouseTravel, "no guess without a world, no travel without a link, off by default, asks by default");
}
Check(!new PluginConfig().SkipMsqCutscenes, "cutscene skip is off by default");
{
    var t = DateTimeOffset.UnixEpoch;
    List<GearCopy>? owned = [new(10, false, true), new(20, true, false)];
    var duty = new DutyGear();
    Dictionary<uint, int>? Step(double at, DutyGear.Place place, ulong who = 1, uint id = 7) => duty.Update(t.AddSeconds(at), place, who, id, () => owned);
    Check(Step(0, DutyGear.Place.Outside) is null && Step(9, DutyGear.Place.Outside) is null, "no question without a duty");
    Step(10, DutyGear.Place.InDuty);
    // Drops: a second 20, a new 30 and an HQ 30. The worn 10 is taken off and a new 40 is put on.
    owned = [new(10, false, false), new(20, true, false), new(20, true, false), new(30, true, false), new(1_000_030, true, false), new(40, true, true)];
    Step(20, DutyGear.Place.InDuty); Step(21, DutyGear.Place.Unavailable);
    Check(Step(22, DutyGear.Place.Outside) is null && Step(24, DutyGear.Place.Outside) is null, "waits for the inventory to settle");
    var gained = Step(25.1, DutyGear.Place.Outside)!;
    Check(gained.Count == 3 && gained[20] == 1 && gained[30] == 1 && gained[1_000_030] == 1, "only new, unworn copies are offered");
    Check(duty.LastDuty == 7, "drops belong to the duty they came from");
    var seen = new Dictionary<uint, List<uint>>();
    Check(DutyGear.Remember(seen, 7, gained.Keys) && !DutyGear.Remember(seen, 7, gained.Keys) && !DutyGear.Remember(seen, 0, gained.Keys) &&
        seen.Count == 1 && seen[7].Order().SequenceEqual(new uint[] { 20, 30 }), "drops are remembered once per duty, HQ and NQ together");
    Check(Step(30, DutyGear.Place.Outside) is null, "asks once per duty");
    Step(40, DutyGear.Place.InDuty); owned = [.. owned, new(50, true, false)];
    Check(Step(50, DutyGear.Place.Outside, 2) is null && Step(60, DutyGear.Place.Outside, 2) is null, "another character is never asked");
    Step(70, DutyGear.Place.InDuty); owned = null;
    Check(Step(80, DutyGear.Place.Outside) is null && Step(90, DutyGear.Place.Outside) is null, "waits while the inventory is not loaded");
    Check(DutyGear.Gained(new Dictionary<uint, int> { [20] = 1 }, [new(20, false, false), new(20, false, false)]).Count == 0, "used copies are never offered");
    Check(DutyGear.Gained(new Dictionary<uint, int> { [20] = 1 }, [new(20, true, false)]).Count == 0, "an unworn copy owned before is not new");

    GearPiece Piece(uint id, string name, uint level, bool sellable = false) => new(id, name, name, level, 95, sellable);
    var sets = GearSet.Build([Piece(1, "Skydeep Sword", 666), Piece(2, "Skydeep Ring of Aiming", 666), Piece(3, "Skydeep Ring of Fending", 666),
        Piece(4, "Skydeep Axe", 700), Piece(5, "Augmented Neo Kingdom Sword", 666), Piece(6, "Augmented Neo Kingdom Axe", 666), Piece(7, "Augmented Neo Kingdom Bow", 666),
        Piece(8, "Augmented Polaris Point", 666), Piece(9, "Skydeep Bow", 666, true)]);
    Check(sets.Count == 2 && sets.Any(set => set.Name == "Skydeep" && set.Pieces.Count == 3) &&
        sets.Any(set => set.Name == "Augmented Neo Kingdom" && set.Pieces.Count == 3), "sets need the same name, item level and sellability");
    var skydeep = sets.Single(set => set.Name == "Skydeep");
    Check(skydeep.Matches("The Skydeep Cenote") && skydeep.Matches("skyd") && skydeep.Matches("ring of aiming") && !skydeep.Matches("sk") && !skydeep.Matches("Origenics"), "sets match dungeon, set and item names");
    var parsed = DungeonGear.Parse("7,8:1-3,9\r\n9:5\n");
    Check(parsed.Count == 3 && parsed[8].SequenceEqual(new uint[] { 1, 2, 3, 9 }) && parsed[9].SequenceEqual(new uint[] { 5 }), "dungeon gear ranges");
    Check(DungeonGear.BuiltIn.Count == 100 && DungeonGear.BuiltIn.Values.All(items => items.Length >= 20 && items.Distinct().Count() == items.Length), "built-in dungeon gear is complete");
    var pieces = new[] { Piece(1, "Skydeep Sword", 666), Piece(2, "Skydeep Axe", 666), Piece(3, "Skydeep Bow", 666), Piece(4, "Skydeep Bow", 666, true), Piece(5, "Odd Ring", 1) };
    var built = DungeonGear.BuiltIn.First();
    var found = DungeonGear.Build([(9000, "the New Place", 100), (9001, "Nothing Known", 95), (built.Key, "Old Place", 20)], GearSet.Build(pieces),
        pieces.Append(Piece(built.Value[0], "Built Sword", 15)).ToDictionary(piece => piece.ItemId), new Dictionary<uint, List<uint>> { [9000] = [2, 4], [built.Key] = [1] });
    Check(found.Count == 2 && found[0].Name == "The New Place" && found[0].Pieces.Select(piece => piece.ItemId).SequenceEqual(new uint[] { 1, 2, 3, 4 }) &&
        found[0].Ticked.Count == 3, "one drop completes a new dungeon, and a tick never adds gear that can be sold");
    Check(found[1].Pieces.Select(piece => piece.ItemId).Order().SequenceEqual(new[] { 1u, built.Value[0] }.Order()), "own drops only add to a built-in dungeon");
    Check(found[0].Matches("new pl") && found[0].Matches("skydeep axe") && !found[0].Matches("odd") && found[0].Group == "Level 100" &&
        found[1].Group == "Level 15-49" && new Dungeon(1, "x", 97, []).Group == "Level 91-99", "dungeon search and groups");
    owned = []; duty = new(); Step(0, DutyGear.Place.InDuty); Step(1, DutyGear.Place.InDuty, id: 8); owned = [new(60, true, false)];
    Step(2, DutyGear.Place.Outside);
    Check(Step(6, DutyGear.Place.Outside)?.Count == 1 && duty.LastDuty == 0, "drops from two duties in a row are not tied to one of them");
    Check(!new PluginConfig().AskDesynthesisAfterDuty, "the question after a duty is off by default");
}
{
    var t = DateTimeOffset.UnixEpoch;
    var state = new SaleListRecovery(t);
    SaleListRecovery.Decision At(double seconds, bool picker = false, bool menu = false, bool list = false,
        bool selected = true, bool same = true, bool blocked = false, bool dialogue = false) =>
        state.Next(t.AddSeconds(seconds), blocked, picker, menu, dialogue, list, selected, same);
    Check(At(2.99, menu:true) == SaleListRecovery.Decision.Wait, "three seconds to settle");
    Check(At(3, menu:true, selected:false) == SaleListRecovery.Decision.Wait, "no action on unknown retainer menu");
    Check(At(4, menu:true) == SaleListRecovery.Decision.Reopen && At(5, menu:true) == SaleListRecovery.Decision.Wait, "one sell menu request");
    Check(At(16, menu:true) == SaleListRecovery.Decision.Skip, "skip after failed reopen from verified menu");
    state = new(t);
    Check(At(3, picker:true) == SaleListRecovery.Decision.Select && At(4, picker:true) == SaleListRecovery.Decision.Wait, "reselect once");
    Check(At(5, dialogue:true) == SaleListRecovery.Decision.Greet && At(6, menu:true) == SaleListRecovery.Decision.Reopen, "recover through greeting and menu");
    Check(At(18, picker:true) == SaleListRecovery.Decision.Skip, "skip at picker without repeated selection");
    state = new(t);
    Check(At(3, list:true, same:false) == SaleListRecovery.Decision.Wait && At(13, list:true, same:false) == SaleListRecovery.Decision.Stop, "never close another list");
    state = new(t);
    Check(At(3, list:true) == SaleListRecovery.Decision.Close && At(4, menu:true) == SaleListRecovery.Decision.Reopen &&
        At(16, list:true) == SaleListRecovery.Decision.Skip, "recover stock read or leave verified list");
    state = new(t);
    Check(At(3, menu:true, blocked:true) == SaleListRecovery.Decision.Wait && At(13, blocked:true) == SaleListRecovery.Decision.Stop, "stop if dialog remains blocked");
}
{
    var file = Path.Combine(Path.GetTempPath(), $"rp-loot-{Guid.NewGuid():N}.json");
    try
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(2000000);
        var loot = new SubmarineLoot(file, _ => {});
        var report = new LootVoyage(21, "A", 0, 100, "One", 1999999, "ABC", time,
            [new(22500, "Ring", 1, 3, 10, false), new(22500, "Ring", 1, 2, 10, false), new(7, "Other", 2, 1, 25, true)]);
        loot.RememberCompany(0, "Invalid");
        loot.RememberCompany(99, "New FC");
        Check(loot.Companies().Count == 1 && loot.Filter(99, time).Count() == 0, "FC available before first voyage");
        loot.Observe(report);
        loot.CheckReturn(21, 100, report.ReturnTime, time);
        Check(loot.Archive.Voyages.Count == 0, "viewing report alone is not collection");
        loot.CheckReturn(21, 100, 0, time);
        loot.Observe(report);
        loot.CheckReturn(21, 100, 0, time);
        Check(loot.Archive.Voyages.Count == 1, "same voyage collected once");
        Check(SubmarineLoot.Value(report.Drops) == 75 && SubmarineLoot.Value(report.Drops.Where(x => PluginConfig.SalvageItemIds.Contains(x.Item))) == 50, "count both reward slots and default salvage only");
        loot.Observe(report with { Slot = 1 });
        loot.CheckReturn(22, 100, 0, time);
        Check(loot.Archive.Voyages.Count == 1 && loot.Pending == null, "company change discards pending report");
        loot.Observe(report with { Slot = 1 });
        loot.CheckReturn(21, 101, 0, time);
        Check(loot.Archive.Voyages.Count == 1, "replacement vessel cannot confirm previous collection");
        loot.Observe(report with { Company = 22, Label = "B" });
        loot.CheckReturn(22, 100, 3000000, time.AddDays(2));
        loot.Archive.Collections["Test"] = [22500];
        loot.Save();
        var copy = new SubmarineLoot(file, _ => {});
        Check(copy.Companies().Count == 3 && copy.Companies()[99] == "New FC", "retain newly seen and historical FCs across reloads");
        Check(copy.Filter(0, time).Count() == 2 && copy.Filter(21, time).Single().Label == "A", "all FCs and single FC after reload");
        Check(copy.Filter(0, time.AddDays(1)).Single().Label == "B" && copy.Archive.Collections["Test"].Contains(22500), "time filter and custom collection persist");
        File.WriteAllText(file, "invalid");
        var bad = new SubmarineLoot(file, _ => {});
        bad.Save();
        Check(bad.Error != null && File.ReadAllText(file) == "invalid", "never overwrite unreadable loot history");
    }
    finally { File.Delete(file); }
}
{
    var t = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    RetainerSaleRecord Sale(ulong retainer, int second, bool message = false) =>
        new(retainer, "R", 402, 23904, false, 1, 949999, 921500, t, t, message, t.AddSeconds(second), "Buyer");
    var group = new[] { Sale(1, 0), Sale(1, 1), Sale(1, 2), Sale(2, 2) };
    Check(SalesVerifier.MergedSameSecond(group, _ => 1) == 1, "same-second sales on two retainers are not duplicates");
    Check(SalesVerifier.MergedSameSecond(group, s => s == 1_000_002 ? 2 : 1) == 0, "both same-second rows on Universalis need no allowance");
    Check(SalesVerifier.MergedSameSecond(new[] { Sale(1, 2), Sale(1, 2) }, _ => 1) == 0, "same retainer twice stays a duplicate");
    Check(SalesVerifier.MergedSameSecond(new[] { Sale(1, 2), Sale(2, 2, true) }, _ => 1) == 0, "game-notice copy stays a duplicate");
}
{
    var refreshTest = new BoardRefresh(5672, 1, 38);
    refreshTest.BeginClose(1000, 42);
    refreshTest.Reply(5673, 1);
    refreshTest.Reply(5672, 2);
    Check(!refreshTest.CanRequest(1200, 5672, true), "ignore unrelated purchase replies");
    refreshTest.Reply(1005672, 1);
    Check(!refreshTest.AcceptFinalize(43) && !refreshTest.CanRequest(1200, 5672, true) && refreshTest.Expired(4000), "missing original teardown times out");
    Check(refreshTest.AcceptFinalize(42) && !refreshTest.CanRequest(1200, 5672, false), "hidden window still exists");
    Check(!refreshTest.AcceptSetup(), "manual reopen before request cancels refresh");
    Check(refreshTest.CanRequest(1200, 5672, true) && !refreshTest.CanRequest(1050, 5672, true) && !refreshTest.CanRequest(4000, 5672, true) && !refreshTest.CanRequest(1200, 999, true), "refresh only matching search in window");
    refreshTest.Header(5672, 46, 0);
    refreshTest.RequestedAt = 1200;
    refreshTest.Header(5673, 46, 0);
    Check(!refreshTest.Ready(46, 46, 10, true, 36), "ignore stale and unrelated headers");
    refreshTest.Header(5672, 46, 0);
    Check(!refreshTest.Ready(46, 46, 10, true, 36) && !refreshTest.Expired(9199) && refreshTest.Expired(9200), "missing setup cannot finish and times out");
    Check(refreshTest.AcceptSetup() && !refreshTest.AcceptSetup() && !refreshTest.AcceptFinalize(42), "accept only one fresh setup and stop on later teardown");
    Check(!refreshTest.Ready(46, 10, 10, false, 0), "46 hits with ten UI rows still loading");
    Check(!refreshTest.Ready(10, 46, 10, true, 36), "partial listing response");
    Check(!refreshTest.Ready(46, 46, 10, false, 0) && !refreshTest.Ready(46, 46, 10, true, 10), "wait for scrollbar range");
    Check(refreshTest.Ready(46, 46, 10, true, 36), "complete 46 listings");
    refreshTest.Header(5672, 5, 0);
    Check(refreshTest.Ready(5, 5, 5, false, 0), "short list needs no scrollbar");
    refreshTest.Header(5672, 0, 0);
    Check(refreshTest.Ready(0, 0, 0, false, 0), "empty result");
    refreshTest.Header(5672, 0, 1);
    Check(!refreshTest.Ready(0, 0, 0, false, 0), "error is not empty success");
    refreshTest.Reply(5672, 1);
    Check(!refreshTest.CanRequest(1300, 5672, true) && refreshTest.ScrollIndex(38) == 37 && refreshTest.ScrollIndex(0) == 0, "one refresh and clamped scroll");
    Check(BoardInputGate.Inside(0, 0, 20, 10) && BoardInputGate.Inside(19, 9, 20, 10), "results bounds include interior");
    Check(!BoardInputGate.Inside(-1, 0, 20, 10) && !BoardInputGate.Inside(20, 9, 20, 10) && !BoardInputGate.Inside(0, 10, 20, 10), "exclude outside clicks");
    long wheel = 0, native = 0;
    Check(BoardInputGate.AllowWheel(ref wheel, 5) && !BoardInputGate.AllowWheel(ref wheel, 254) && BoardInputGate.AllowWheel(ref wheel, 255), "throttle wheel logs");
    Check(BoardInputGate.AllowWheel(ref native, 5), "separate native event throttle");
}
{
    Check(!PurchaseTrace.InErrorWindow(null, 5) && !PurchaseTrace.InErrorWindow(6, 5), "ignore unrelated errors");
    Check(PurchaseTrace.InErrorWindow(1, 1) && PurchaseTrace.InErrorWindow(1, 5000) && !PurchaseTrace.InErrorWindow(1, 5001), "only five seconds after dialog input");
    Check(PurchaseTrace.ErrorText("a\nb") == "a b" && PurchaseTrace.ErrorText(new string('A', 200)).Length == 180, "bounded single-line error");
    var trace = new PurchaseTrace();
    var lines = new List<string>();
    trace.Request(50, 1, false, 0);
    Check(trace.Response(1000050, 1, 150).Contains("elapsedMs=150"), "HQ response ID offset");
    Check(trace.Request(42, 2, true, 0).Contains("source=rpm"), "remote request");
    Check(trace.Response(42, 1, 200).Contains("unmatched"), "wrong quantity");
    Check(trace.Response(42, 2, 300).Contains("elapsedMs=300"), "matching response");
    Check(trace.Request(45, 1, false, 500).Contains("source=other"), "non-rpm request");
    trace.Expire(15499, lines.Add);
    Check(lines.Count == 0, "no early timeout");
    trace.Expire(15500, lines.Add);
    trace.Expire(16000, lines.Add);
    Check(lines.Count == 1 && lines[0].Contains("outcome unknown"), "one timeout");
    trace.Request(46, 1, false, 17000);
    trace.Request(46, 1, true, 17100);
    Check(trace.Response(46, 1, 17200).Contains("ambiguous"), "duplicate requests");
}
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
void Reject(Action action, string name) { try { action(); } catch (InvalidOperationException) { checks++; return; } throw new Exception(name); }
{
    ulong login = 1;
    var rules = new PluginConfig { LoggedIn = () => login, ExcludedItemIds = [100], DesynthesisItemIds = [200] };
    Check(Enum.GetValues<RuleList>().All(k => rules.EditorId(k) == 0), "all lists default to shared");
    Check(new PluginConfig().ShowInventoryDesynthesisButton && !new PluginConfig().ShowDesynthesisList, "inventory desynthesis button defaults on, behind the hidden list");
rules.ListEditors[RuleList.Desynthesis] = PluginConfig.FollowLogin;
    rules.Edit(RuleList.Desynthesis).Items.Add(201);
    rules.Edit(RuleList.Exceptions).Items.Add(101);
    rules.Normalize();
    Check(rules.DesynthesisItemIds.SequenceEqual([200u]) && rules.Active(RuleList.Desynthesis).Items.Contains(201), "shared data stays separate");
    login = 2;
    Check(rules.Active(RuleList.Exceptions).Items.Contains(101) && !rules.Active(RuleList.Desynthesis).Items.Contains(201), "mixed scopes follow login");
    rules.ListEditors[RuleList.Desynthesis] = 1;
    rules.Edit(RuleList.Desynthesis).Items.Remove(200);
    rules.CommitLists();
    Check(rules.Active(RuleList.Desynthesis).Items.SequenceEqual([200u]), "editing offline owner cannot redirect automation");
    rules.Shortcut(RuleList.Desynthesis).Items.Add(202);
    rules.CommitLists();
    Check(rules.Edit(RuleList.Desynthesis).Items.SequenceEqual([201u]), "right click uses logged-in owner");
    rules.ListEditors[RuleList.Batch] = 1;
    rules.Edit(RuleList.Batch).Amounts[9] = 5;
    rules.Edit(RuleList.Batch).Maximums[9] = 20;
    rules.ListEditors[RuleList.Prices] = 1;
    rules.Edit(RuleList.Prices).Prices[9] = 2;
    rules.CommitLists();
    var restoredRules = JsonSerializer.Deserialize<PluginConfig>(JsonSerializer.Serialize(rules))!;
    restoredRules.LoggedIn = () => 1;
    Check(restoredRules.Active(RuleList.Batch).Maximums[9] == 20 && restoredRules.PriceScopeFor(9) == 2, "batch and price overrides reload");
    Check(restoredRules.Active(RuleList.Desynthesis).Items.SequenceEqual([201u]), "hidden shared entry survives reload");
    ulong scopeLogin = 1;
    var scopes = new PluginConfig { LoggedIn = () => scopeLogin };
    scopes.SetItemScope(0, 7, 1);
    scopes.SetItemScope(1, 7, 2);
    scopes = JsonSerializer.Deserialize<PluginConfig>(JsonSerializer.Serialize(scopes))!;
    scopes.LoggedIn = () => scopeLogin;
    Check(scopes.PriceScopeFor(7) == 2 && scopes.ItemScopeFor(2, 7) == 1, "one item uses a different market per character after reload");
    scopeLogin = 2;
    Check(scopes.PriceScopeFor(7) == 1 && scopes.ItemScopeChoice(2, 7) == null, "other characters follow the shared market");
    scopes.SetItemScope(2, 7, -1);
    Check(scopes.PriceScopeFor(7) == 0 && scopes.ItemScopeChoice(2, 7) == -1 && scopes.ItemScopeFor(1, 7) == 2, "a character can use the Pricing setting instead");
    scopes.SetItemScope(2, 7, null);
    Check(scopes.PriceScopeFor(7) == 1 && scopes.Changes(RuleList.Prices, 2) == null, "following all characters again leaves nothing behind");
    scopes.SetItemScope(0, 7, null);
    Check(scopes.PriceScopeFor(7) == 0 && scopes.ItemScopeFor(1, 7) == 2, "removing the shared market keeps the character's own");
    scopes.EnsureChanges(RuleList.Prices, 2).Independent = true;
    scopes.SetItemScope(0, 7, 1);
    Check(scopes.PriceScopeFor(7) == 0, "a separate list ignores the shared market");
    scopes.SetItemScope(2, 7, 2);
    scopes.SetItemScope(2, 7, null);
    Check(scopes.Changes(RuleList.Prices, 2)?.Independent == true, "a separate list stays separate when emptied");
    Check(!SettingsBackup.Export(rules)["Settings"]!.AsObject().ContainsKey("CharacterLists"), "personal lists stay out of portable backups");
    SettingsProfiles.Initialize(rules);
    SettingsProfiles.Create(rules, "Separate");
    rules.EnsureChanges(RuleList.Exceptions, 2).Independent = true;
    rules.CommitLists();
    Check(rules.Active(RuleList.Exceptions).Items.Count == 0, "independent list ignores shared items");
    rules.EnsureChanges(RuleList.Exceptions, 2).CopyMissing(rules.Shared(RuleList.Exceptions).Read(), rules.ForOwner(RuleList.Exceptions, 1).Read());
    rules.CommitLists();
    Check(rules.Active(RuleList.Exceptions).Items.Count == 2, "copy missing entries");
    SettingsProfiles.Switch(rules, "Default");
    Check(rules.Changes(RuleList.Exceptions, 2) == null && rules.Active(RuleList.Desynthesis).Items.Contains(202), "local overrides follow profile without leaking");
}
var c = new PluginConfig { AutoRunFullSequence = true, ExcludedItemIds = [42], BatchSaleQuantities = new() { [42] = 3 } };
c.UniversalisPendingItemIds.Add(99);
Check(SettingsProfiles.Initialize(c) && c.ActiveSettingsProfile == "Default", "existing setup becomes Default");
Check(!SettingsProfiles.Initialize(c), "initialization is idempotent");
{
    var sales = new PluginConfig();
    SettingsProfiles.Initialize(sales);
    SettingsProfiles.Create(sales, "Other");
    var at = DateTimeOffset.UnixEpoch;
    sales.SalesHistory.Add(new RetainerSaleRecord(1, "R", 402, 5, false, 1, 10, 9, at, at));
    SettingsProfiles.Switch(sales, "Default");
    Check(sales.SalesHistory.Count == 1, "switching profiles keeps sales recorded on another profile");
    Check(sales.SettingsProfiles.Values.All(json => !json.Contains(nameof(PluginConfig.SalesHistory))), "profiles do not store sales history");
    sales.SettingsProfiles["Old"] = "{\"SalesHistory\":[],\"ShowSniper\":true}";
    Check(SettingsProfiles.Initialize(sales) && !sales.SettingsProfiles["Old"].Contains("SalesHistory"), "old profiles drop stored sales on load");
    var only = new RetainerSaleRecord(2, "S", 403, 7, true, 2, 20, 18, at, at);
    var profileJson = JsonSerializer.Serialize(new PluginConfig { SalesHistory = [sales.SalesHistory[0], only],
        RetainerOwners = new() { [2] = "Alt" }, SubmarineOverviews = new() { [5] = [] } });
    sales.SettingsProfiles["Older"] = profileJson;
    SettingsProfiles.Initialize(sales);
    Check(sales.SalesHistory.Count == 2 && sales.SalesHistory.Contains(only), "sales only in an inactive profile merge into history once");
    Check(sales.RetainerOwners.ContainsKey(2) && sales.SubmarineOverviews.ContainsKey(5), "profile-only owners and submarines merge");
    Check(!SettingsProfiles.Initialize(sales) && sales.SalesHistory.Count == 2, "merge is not repeated");
}
{
    PriceProposal Priced(uint price, uint? cheaperHq = null) => new(price + 1, price, 5, null) { CheaperHqPrice = cheaperHq };
    Check(RepeatListing.UnchangedStatus(Priced(100), 100, true, false) == "Already priced", "correct repeat listing is not opened");
    Check(RepeatListing.UnchangedStatus(Priced(90), 100, true, false) is null, "undercut repeat listing is opened");
    Check(RepeatListing.UnchangedStatus(Priced(110), 100, true, false) is null, "allowed increase is opened");
    Check(RepeatListing.UnchangedStatus(Priced(110), 100, null, true) is null, "increase that needs asking is opened");
    Check(RepeatListing.UnchangedStatus(Priced(110), 100, false, false) == "Price increase disabled in Settings", "disabled increase is not opened");
    Check(RepeatListing.UnchangedStatus(Priced(110, 80), 100, false, true) is null, "cheaper HQ review is opened");
    Check(RepeatListing.UnchangedStatus(Priced(100), 100, true, true) is null, "review reason is opened");
    Check(RepeatListing.UnchangedStatus(new PriceProposal(0, 0, 0, "No price"), 100, false, false) is null, "failed price is opened");
}
{
    ulong[] ids = [1, 2, 3];
    Check(LastRetainerVisit.IsLast(ids, 2, new Dictionary<ulong, int>()), "final retainer is the last visit");
    Check(!LastRetainerVisit.IsLast(ids, 0, new Dictionary<ulong, int> { [2] = 0, [3] = 4 }), "a later retainer with listings is still visited");
    Check(LastRetainerVisit.IsLast(ids, 0, new Dictionary<ulong, int> { [2] = 0, [3] = 0 }), "later empty retainers are not visited");
    Check(!LastRetainerVisit.IsLast(ids, 1, new Dictionary<ulong, int> { [2] = 0 }), "unknown listing count may still be visited");
    Check(!LastRetainerVisit.IsLast(ids, 3, new Dictionary<ulong, int>()), "no visit after the queue ends");
}
{
    var folder = Path.Combine(Path.GetTempPath(), "rp-sales-" + Guid.NewGuid().ToString("N"));
    var file = Path.Combine(folder, "sales-history.json");
    var warnings = new List<string>();
    SalesHistoryFile New() => new(file, warnings.Add);
    RetainerSaleRecord Sale(uint item, uint price = 10) => new(1, "R", 402, item, false, 1, price, 9, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
    PluginConfig Loaded(SalesStorage storage, params RetainerSaleRecord[] inSettings)
    {
        var loaded = new PluginConfig { SalesStorage = storage, SalesHistory = [.. inSettings] };
        New().Load(loaded);
        return loaded;
    }
    try
    {
        var config = Loaded(SalesStorage.Unknown, Sale(1), Sale(2));
        Check(config.SalesHistory.Count == 2 && config.ShouldSerializeSalesHistory(), "sales stay in settings until the file is written");
        var store = New(); store.Load(config); store.Save(config);
        Check(File.Exists(file) && !config.ShouldSerializeSalesHistory(), "sales move to their own file");
        Check(Loaded(SalesStorage.OwnFile).SalesHistory.SequenceEqual(config.SalesHistory), "moved sales load unchanged and in order");
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp); store.Save(config);
        Check(File.GetLastWriteTimeUtc(file) == stamp, "unchanged sales are not rewritten");
        config.SalesHistory[0] = Sale(1, 20); store.Save(config);
        Check(Loaded(SalesStorage.OwnFile).SalesHistory[0].UnitPrice == 20, "edited sale is written");
        config.SalesHistory.RemoveAt(1); store.Save(config);
        Check(Loaded(SalesStorage.OwnFile).SalesHistory.Count == 1, "removed sale stays removed");
        Check(Loaded(SalesStorage.Unknown, Sale(9)).SalesHistory.Count == 2, "sales recorded by an older version merge");
        Check(Loaded(SalesStorage.Settings, Sale(7)).SalesHistory is [{ ItemId: 7 }], "settings copy wins after a failed file write");
        SettingsBackup.Apply(config, SettingsBackup.Export(new PluginConfig())["Settings"]!.AsObject(), false);
        Check(config.SalesStorage == SalesStorage.OwnFile, "backups and profiles do not change where sales are stored");
        File.WriteAllText(file, "{broken");
        Check(Loaded(SalesStorage.OwnFile).SalesHistory.Count == 2 && Directory.GetFiles(folder, "*.unreadable-*").Length == 1, "broken file falls back to backup and is kept");
        store = New(); config = new PluginConfig { SalesStorage = SalesStorage.OwnFile }; store.Load(config); store.Save(config);
        Check(Loaded(SalesStorage.OwnFile).SalesHistory.Count == 2, "restored sales repair the file");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            File.Delete(file + ".bak");
            store = New(); config = new PluginConfig { SalesStorage = SalesStorage.OwnFile }; store.Load(config);
            config.SalesHistory.Add(Sale(5)); store.Save(config);
            Check(config.ShouldSerializeSalesHistory(), "locked file keeps new sales in settings");
        }
        store.Save(config);
        Check(Loaded(config.SalesStorage, [.. config.SalesHistory]).SalesHistory.Count == 3, "locked file is not replaced and merges later");
        Directory.Delete(folder, true); File.WriteAllText(folder, "");
        config = new PluginConfig { SalesHistory = [Sale(1)] }; New().Save(config);
        Check(config.SalesStorage == SalesStorage.Settings && config.ShouldSerializeSalesHistory(), "failed write keeps sales in settings");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); if (File.Exists(folder)) File.Delete(folder); }
}
SettingsProfiles.Create(c, "Gathering");
c.AutoRunFullSequence = false; c.ExcludedItemIds.Add(43); c.BatchSaleQuantities[42] = 8;
SettingsProfiles.Switch(c, "Default");
Check(c.AutoRunFullSequence && c.ExcludedItemIds.SequenceEqual(new uint[] {42}) && c.BatchSaleQuantities[42] == 3, "settings lists quantities isolated");
Check(c.UniversalisPendingItemIds.SequenceEqual(new uint[] {99}) && c.SettingsProfiles.Count == 2, "shared caches and library preserved");
SettingsProfiles.Switch(c, "Gathering");
Check(!c.AutoRunFullSequence && c.ExcludedItemIds.Contains(43) && c.BatchSaleQuantities[42] == 8, "switch saves outgoing edits");
var reloaded = JsonSerializer.Deserialize<PluginConfig>(JsonSerializer.Serialize(c))!;
SettingsProfiles.Initialize(reloaded); SettingsProfiles.Switch(reloaded, "Default");
Check(reloaded.ActiveSettingsProfile == "Default" && reloaded.ExcludedItemIds.Count == 1, "file round trip retains profiles");
var exported = SettingsBackup.Export(c)["Settings"]!.AsObject();
Check(!exported.ContainsKey("SettingsProfiles") && !exported.ContainsKey("ActiveSettingsProfile") && !exported.ContainsKey("UniversalisPendingItemIds"), "portable backups exclude library and cache");
SettingsBackup.Apply(reloaded, exported, false);
Check(reloaded.SettingsProfiles.Count == 2 && reloaded.ActiveSettingsProfile == "Default" && reloaded.ExcludedItemIds.Contains(43), "import updates current settings and preserves library");
SettingsProfiles.Rename(c, "Gathering", "Farm");
Check(c.ActiveSettingsProfile == "Farm" && !c.SettingsProfiles.ContainsKey("Gathering"), "active rename");
Reject(() => SettingsProfiles.Create(c," default "), "case-insensitive duplicate rejected");
Reject(() => SettingsProfiles.Create(c,"  "), "empty name rejected");
Reject(() => SettingsProfiles.Delete(c,"Farm"), "active delete rejected");
SettingsProfiles.Delete(c,"Default"); Check(c.SettingsProfiles.Count == 1,"inactive delete");
c.SettingsProfiles["Broken"] = "invalid json";
var before = c.ExcludedItemIds.ToArray();
try { SettingsProfiles.Switch(c,"Broken"); throw new Exception("invalid accepted"); } catch (JsonException) { checks++; }
Check(c.ActiveSettingsProfile == "Farm" && before.SequenceEqual(c.ExcludedItemIds),"invalid profile leaves settings intact");
var capConfig = new PluginConfig { ItemListingCaps = new() { [5] = 0, [0] = 3, [7] = 2_000_000, [8] = 4 } };
capConfig.Normalize();
Check(capConfig.ListingCapFor(5) == 0 && capConfig.ListingCapFor(0) == 0 && capConfig.ListingCapFor(99) == 0, "listing cap: zero, item 0 and missing mean no cap");
Check(capConfig.ListingCapFor(7) == 999_999 && capConfig.ListingCapFor(8) == 4 && capConfig.ItemListingCaps.Count == 2, "listing cap: clamped and kept");
var capRoundTrip = JsonSerializer.Deserialize<PluginConfig>(JsonSerializer.Serialize(capConfig))!;
capRoundTrip.Normalize();
Check(capRoundTrip.ListingCapFor(8) == 4, "listing cap survives a file round trip");
Check(ShiftStopPolicy.ShouldStop(true,true,true,false,true), "standalone venture stop");
Check(ShiftStopPolicy.ShouldStop(true,true,true,true,false), "full sequence stop");
Check(!ShiftStopPolicy.ShouldStop(false,true,true,true,true), "toggle respected");
Check(!ShiftStopPolicy.ShouldStop(true,false,true,true,true), "requires shift");
Check(!ShiftStopPolicy.ShouldStop(true,true,false,true,true), "bell scope");
Check(!ShiftStopPolicy.ShouldStop(true,true,true,false,false), "idle ignored");
var teleportRetry = new TeleportRetry();
var tripClock = DateTimeOffset.UnixEpoch.AddHours(1);
Check(!teleportRetry.Waiting(tripClock) && !teleportRetry.Exhausted, "first teleport is immediate");
teleportRetry.Requested(tripClock);
Check(teleportRetry.Waiting(tripClock.AddSeconds(4)) && !teleportRetry.Waiting(tripClock.AddSeconds(5)), "teleport retried after quiet period");
teleportRetry.Busy(tripClock.AddSeconds(20));
Check(teleportRetry.Waiting(tripClock.AddSeconds(24)), "casting or loading restarts the wait");
teleportRetry.Requested(tripClock.AddSeconds(30)); teleportRetry.Requested(tripClock.AddSeconds(40));
Check(teleportRetry.Exhausted && teleportRetry.Waiting(tripClock.AddSeconds(41)), "last attempt still gets time to finish");
teleportRetry.Reset();
Check(!teleportRetry.Exhausted && !teleportRetry.Waiting(tripClock), "new trip resets attempts");
var rejected = new ListingRunRejections();
rejected.Record(42,false,new PriceProposal(1,0,1,"one gil",Rejection: PriceRejection.CannotUndercutOneGil));
Check(rejected.Contains(42,false) && !rejected.Contains(42,true), "one-gil rejection shared across retainers but quality separate");
rejected.Record(43,true,new PriceProposal(50,0,1,"minimum",Rejection: PriceRejection.BelowMinimum));
Check(rejected.Contains(43,true), "minimum-price rejection remembered");
rejected.Record(44,false,new PriceProposal(0,0,0,"temporary HTTP failure"));
Check(!rejected.Contains(44,false), "temporary failures not remembered");
rejected.Record(45,false,new PriceProposal(10,9,1,null));
Check(!rejected.Contains(45,false), "successful quote not rejected");
rejected.Clear();
Check(!rejected.Contains(42,false) && !rejected.Contains(43,true), "new run clears rejection memory");
rejected.ApprovePrice(42, false, 473_685);
rejected.Clear();
Check(rejected.ApprovedPrice(42, false) == 473_685 && rejected.ApprovedPrice(42, true) is null && rejected.ApprovedPrice(43, false) is null, "chosen part price lasts across phases, per item and quality");
rejected.ForgetDeclined();
Check(rejected.ApprovedPrice(42, false) is null, "a new run asks again");
var clock = DateTimeOffset.UtcNow;
PriceSnapshot Quote(uint price) => new(42,74,PriceSource.Local,clock,[new MarketListing(42,false,price,1,99,false)]);
var one = PriceCalculator.Calculate(Quote(1),42,74,false,new HashSet<ulong>(),1,clock,null);
Check(one.Rejection == PriceRejection.CannotUndercutOneGil, "real one-gil quote classified");
var low = PriceCalculator.Calculate(Quote(100),42,74,false,new HashSet<ulong>(),100,clock,null);
Check(low.Rejection == PriceRejection.BelowMinimum, "real below-minimum quote classified");
Check(BelowVendorPolicy.OfferAtOneGilFloor(one.Rejection, 1), "one-gil NPC payout offers vendor review");
Check(BelowVendorPolicy.OfferAtOneGilFloor(one.Rejection, 5), "higher NPC payout offers vendor review");
Check(!BelowVendorPolicy.OfferAtOneGilFloor(one.Rejection, 0), "unsellable item skips vendor review");
Check(!BelowVendorPolicy.OfferAtOneGilFloor(low.Rejection, 5), "other minimum-price rejections keep their behavior");
var match = PriceCalculator.Calculate(Quote(1),42,74,false,new HashSet<ulong>(),1,clock,null,strategy:PriceStrategy.MatchLowest);
Check(match.CanApply && match.Rejection == PriceRejection.None, "allowed matching one-gil not rejected");
{
    PriceSnapshot Mixed(uint nq, uint hq, ulong hqRetainer = 98, bool mannequin = false) => new(42,74,PriceSource.Local,clock,
        [new MarketListing(42,false,nq,1,99,false), new MarketListing(42,true,hq,1,hqRetainer,mannequin)]);
    var mine = new HashSet<ulong> { 77 };
    var dearNq = PriceCalculator.Calculate(Mixed(5000,3000),42,74,false,mine,1,clock,null);
    Check(dearNq.CanApply && dearNq.SuggestedPrice == 4999 && dearNq.CheaperHqPrice == 2999, "normal quality above high quality offers the HQ-based price");
    Check(PriceCalculator.Calculate(Mixed(2000,3000),42,74,false,mine,1,clock,null).CheaperHqPrice is null, "normal quality below high quality needs no review");
    Check(PriceCalculator.Calculate(Mixed(5000,3000),42,74,true,mine,1,clock,null).CheaperHqPrice is null, "high quality items are never compared upward");
    Check(PriceCalculator.Calculate(Mixed(5000,3000,77),42,74,false,mine,1,clock,null).CheaperHqPrice is null, "own high-quality listings are ignored");
    Check(PriceCalculator.Calculate(Mixed(5000,3000,98,true),42,74,false,mine,1,clock,null).CheaperHqPrice is null, "mannequin high-quality listings are ignored");
    Check(PriceCalculator.Calculate(Mixed(5000,3000),42,74,false,mine,3000,clock,null).CheaperHqPrice == 3000, "the HQ-based price is raised to the minimum price");
    Check(PriceCalculator.Calculate(Mixed(5000,3000),42,74,false,mine,3500,clock,null).CheaperHqPrice is null, "no HQ-based price is offered when the minimum is above the cheapest HQ listing");
}
Check(BelowVendorPolicy.RequiresReview(false,0,799,1000), "new listing warns below vendor example");
Check(BelowVendorPolicy.RequiresReview(false,0,800,1000), "matching below-vendor price warns");
Check(BelowVendorPolicy.RequiresReview(false,0,1000,1000), "equal vendor price nets less after tax");
Check(BelowVendorPolicy.RequiresReview(false,0,133,126), "Piety Materia VI example nets no more than NPC");
Check(!BelowVendorPolicy.RequiresReview(false,0,134,126), "first price netting more than NPC allowed");
Check(BelowVendorPolicy.NetAfterTax(999_999_999) == 949_999_999, "maximum price tax does not overflow");
Check(!BelowVendorPolicy.RequiresReview(false,0,1100,1000), "above vendor price allowed");
Check(!BelowVendorPolicy.RequiresReview(false,0,1,0), "no NPC sale value does not warn");
Check(BelowVendorPolicy.RequiresReview(true,1200,799,1000), "existing reduction still warns");
Check(!BelowVendorPolicy.RequiresReview(true,700,799,1000), "existing increases keep established behavior");
{
    Check(PartProfitPolicy.LowestPrice(400_000, 50_000) == 473_685, "400k part needs 473,685 for 50k profit after tax");
    Check(PartProfitPolicy.Profit(473_685, 400_000) >= 50_000 && PartProfitPolicy.Profit(473_684, 400_000) < 50_000, "lowest price is exact");
    Check(PartProfitPolicy.Profit(424_888, 400_000) == 3_643, "real 403,643 gil sale made 3,643 profit");
    foreach (var cost in PartProfitPolicy.DefaultCosts.Values.Concat([1, 7, 425_000, 475_000, 999_999_999]))
    {
        var lowest = PartProfitPolicy.LowestPrice(cost, 50_000);
        Check(lowest == PriceCalculator.MaximumPrice || (PartProfitPolicy.Profit(lowest, cost) >= 50_000 && PartProfitPolicy.Profit(lowest - 1, cost) < 50_000), $"lowest price for cost {cost}");
    }
    var today = DateTimeOffset.UtcNow;
    MarketSale Sold(uint price, double daysAgo, bool hq = false) => new(hq, price, 74, null, today.AddDays(-daysAgo));
    Check(PartProfitPolicy.Average([Sold(400_000, 1), Sold(500_000, 6.9), Sold(900_000, 7.1), Sold(900_000, 1, true)], false, today, 100) ==
        new RecentSalesAverage(450_000, 2, true), "week average ignores older and other-quality sales");
    Check(PartProfitPolicy.Average([Sold(900_000, 8)], false, today, 100) is null && PartProfitPolicy.Average(null, false, today, 100) is null, "no recent sales has no average");
    Check(PartProfitPolicy.Average(Enumerable.Repeat(Sold(400_000, 2), 100).ToArray(), false, today, 100) is { WholeWeek: false, Price: 400_000 }, "a full page of recent sales may miss older ones");
    Check(PartProfitPolicy.Average(Enumerable.Repeat(Sold(400_000, 2), 100).Append(Sold(400_000, 20)).ToArray(), false, today, 100) is { WholeWeek: false, Sales: 100 }, "a full page is noticed next to another region's older sales");
    Check(PartProfitPolicy.LowestPrice(0, 50_000) == 0, "unknown cost never asks");
    Check(PartProfitPolicy.AboveLowest(500_000, 400_000, 3)?.Contains($"{100_000:N0} gil (25%)") == true, "a price above the lowest listing is pointed out");
    Check(PartProfitPolicy.AboveLowest(400_000, 400_000, 3) is null && PartProfitPolicy.AboveLowest(399_999, 400_000, 3) is null, "matching or undercutting the lowest listing does not warn");
    Check(PartProfitPolicy.AboveLowest(500_000, 400_000, 0) is null, "a sales median is not treated as a listing");
    Check(PartProfitPolicy.CostFor(new Dictionary<uint, int> { [5] = 475_000 }, 5, "Shark-class Bridge") == 475_000, "edited cost wins");
    Check(PartProfitPolicy.CostFor(null, 5, "Shark-class Pressure Hull") == 400_000, "sheet cost is the default");
}
var pendingSlots = new[] { (Item: 42, Slot: 3), (Item: 43, Slot: 4), (Item: 42, Slot: 5) };
var refreshedSlots = new[] { (Item: 42, Slot: 0), (Item: 42, Slot: 1), (Item: 43, Slot: 2) };
Check(ListingRefresh.TryRemap(pendingSlots, refreshedSlots, x => x.Item, out var mapped) &&
    mapped.Select(x => x.Slot).SequenceEqual(new[] { 0, 2, 1 }), "withdrawal refresh maps changed slots and consumes duplicates once");
Check(!ListingRefresh.TryRemap(pendingSlots, refreshedSlots.Take(2).ToArray(), x => x.Item, out mapped) && mapped.Count == 0,
    "changed inventory rejects entire remap");
Check(ListingRefresh.TryRemap(Array.Empty<int>(), Array.Empty<int>(), x => x, out var empty) && empty.Count == 0, "last sold listing can finish traversal");
// Live World repricing must exclude every owned retainer and separate HQ/NQ.
var ownIds = new HashSet<ulong> { 21, 22 };
PriceSnapshot Live(params MarketListing[] listings) => new(42, 74, PriceSource.Local, clock, listings);
MarketListing Listing(uint price, ulong owner, bool hq = false) => new(42, hq, price, 1, owner, false);
PriceProposal LivePrice(PriceSnapshot snapshot, bool hq = false) =>
    PriceCalculator.Calculate(snapshot, 42, 74, hq, ownIds, 1, clock, null);
var localQuote = Live(Listing(10, 21), Listing(20, 22), Listing(100, 99), Listing(5, 98, true));
var localPrice = LivePrice(localQuote);
Check(localPrice.CanApply && localPrice.SuggestedPrice == 99 && localPrice.MatchingListings == 1,
    "live World pricing ignores both owned retainers and other-quality offers");
Check(LivePrice(localQuote, true).SuggestedPrice == 4, "live HQ pricing uses HQ offers");
Check(!LivePrice(Live(Listing(10, 21), Listing(20, 22))).CanApply, "own-only local market leaves price unchanged");
Check(!LivePrice(Live()).CanApply, "empty local market leaves price unchanged");
Check(!LivePrice(Live(Listing(100, 0))).CanApply, "unknown local owner blocks repricing");
Check(!LivePrice(localQuote with { IsComplete = false }).CanApply, "partial local response blocks repricing");
Check(!LivePrice(localQuote with { ItemId = 43 }).CanApply, "wrong-item local response blocks repricing");
Check(!LivePrice(localQuote with { WorldId = 75 }).CanApply, "wrong-world local response blocks repricing");
var vendorOnly = new PluginConfig { DontMarketItemIds = [0, 42, 42], RetainerSaleWhitelistItemIds = [42] };
vendorOnly.Normalize();
Check(vendorOnly.DontMarketItemIds.SequenceEqual(new uint[] {42}), "Don't market normalizes IDs");
Check(!vendorOnly.ExcludedItemIds.Contains(42) && !vendorOnly.DontVendorItemIds.Contains(42) &&
    vendorOnly.RetainerSaleWhitelistItemIds.Contains(42), "vendor-only configuration keeps market blocking separate from sale protections");
var vendorOnlyRestored = new PluginConfig();
SettingsBackup.Apply(vendorOnlyRestored, SettingsBackup.Export(vendorOnly)["Settings"]!.AsObject(), false);
Check(vendorOnlyRestored.DontMarketItemIds.Contains(42) && vendorOnlyRestored.RetainerSaleWhitelistItemIds.Contains(42),
    "Don't market and vendor whitelist survive settings restore");
var visibility = new PluginConfig();
Check(!visibility.ShowSniper && !visibility.ShowDesynthesisList && visibility.ShowDebugStatus,
    "visibility defaults hide Sniper/Desynthesis and show Debug status");
visibility.ShowSniper = visibility.ShowDesynthesisList = true;
visibility.ShowDebugStatus = false;
var restoredVisibility = new PluginConfig();
SettingsBackup.Apply(restoredVisibility, SettingsBackup.Export(visibility)["Settings"]!.AsObject(), false);
Check(restoredVisibility.ShowSniper && restoredVisibility.ShowDesynthesisList && !restoredVisibility.ShowDebugStatus,
    "visibility choices including false survive settings backup/restore");
Check(new PluginConfig().ShowDontMarket, "Don't market visible by default");
var closeTest = new MarketComparisonRetry();
var closeStart = DateTimeOffset.UnixEpoch;
Check(!closeTest.TakeCloseRetry(closeStart, true, false), "no close without rejection");
Check(closeTest.TrySchedule(0x70000003, closeStart) && !closeTest.TakeCloseRetry(closeStart.AddMilliseconds(999), true, false), "allow initial close to finish");
Check(!closeTest.TakeCloseRetry(closeStart.AddSeconds(1), false, false) && !closeTest.TakeCloseRetry(closeStart.AddSeconds(1), true, true), "leave closed and busy searches alone");
Check(closeTest.TakeCloseRetry(closeStart.AddSeconds(2), true, false) && !closeTest.TakeCloseRetry(closeStart.AddSeconds(3), true, false), "only one extra close");
Check(closeTest.StateChanged(true, false) && !closeTest.StateChanged(true, false) && closeTest.StateChanged(false, true), "log transitions only");
Check(closeTest.TrySchedule(0x70000003, closeStart.AddSeconds(4)) && closeTest.TakeCloseRetry(closeStart.AddSeconds(5), true, false), "new rejection resets close guard");
closeTest.Reset();
Check(!closeTest.TakeCloseRetry(closeStart.AddSeconds(6), true, false), "reset disarms extra close");
var retry = new MarketComparisonRetry();
Check(!retry.TrySchedule(1, clock) && retry.Attempts == 0, "unknown market errors are not retried");
Check(retry.TrySchedule(0x70000003, clock) && !retry.IsReady(clock.AddMilliseconds(499)), "market retry waits at least half a second");
Check(retry.IsReady(clock.AddMilliseconds(500)), "market retry ready after half a second");
Check(retry.TrySchedule(0x70000003, clock.AddSeconds(1)) && !retry.IsReady(clock.AddMilliseconds(1999)), "second rejection gets a longer cooldown");
Check(retry.IsReady(clock.AddMilliseconds(2000)), "second retry is ready after 1000 ms");
Check(retry.TrySchedule(0x70000003, clock.AddSeconds(2)) && retry.DelayMilliseconds == 2000, "third retry waits two seconds");
Check(!retry.TrySchedule(0x70000003, clock.AddSeconds(5)), "third retry is the last attempt");
retry.Reset();
Check(retry.Attempts == 0 && retry.IsReady(clock), "next listing gets a fresh bounded retry allowance");
Check(!new PluginConfig().ShowAutomationList, "Automation tab hidden by default");
var historyOnly = Live() with { Sales = [
    new MarketSale(false, 50, 74, "Home", clock.AddDays(-1)),
    new MarketSale(false, 70, 74, "Home", clock.AddDays(-2)),
    new MarketSale(false, 60, 74, "Home", clock.AddDays(-45)),
    new MarketSale(true, 500, 74, "Home", clock.AddDays(-1)),
    new MarketSale(false, 999, 74, "Home", clock.AddDays(-46))] };
PriceProposal HistoryPrice(PriceSnapshot quote, bool allow = true) =>
    PriceCalculator.Calculate(quote, 42, 74, false, ownIds, 1, clock, null, requireRecentSale: false, allowSalesFallback: allow);
var historyPrice = HistoryPrice(historyOnly);
Check(historyPrice.CanApply && historyPrice.UsedSalesFallback && historyPrice.SaleHistoryMedian == 60 && historyPrice.SuggestedPrice == 59,
    "empty local market uses matching-quality recent sale median with selected undercut rule");
foreach (var count in new[] { 0, 1, 2 })
{
    var limited = HistoryPrice(historyOnly with { Sales = historyOnly.Sales!.Take(count).ToArray() });
    Check(!limited.CanApply && limited.Rejection == PriceRejection.InsufficientHistory && limited.MatchingSales == count,
        $"{count} recent matching sales require user review");
}
Check(!HistoryPrice(historyOnly, false).CanApply, "history fallback requires caller permission");
Check(!HistoryPrice(historyOnly with { IsComplete = false }).CanApply, "failed or partial market response cannot use history");
Check(!HistoryPrice(historyOnly with { Sales = [] }).CanApply, "empty sale history leaves price unchanged");
Check(!HistoryPrice(historyOnly with { Sales = [new MarketSale(false,50,74,"Home",clock.AddDays(-46))] }).CanApply,
    "expired local sales cannot set price");
Check(!HistoryPrice(historyOnly with { Sales = [new MarketSale(true,50,74,"Home",clock.AddDays(-1))] }).CanApply,
    "HQ history cannot price NQ item");
var liveCompetitor = HistoryPrice(historyOnly with { Listings = [Listing(100,99)] });
Check(liveCompetitor.CanApply && !liveCompetitor.UsedSalesFallback && liveCompetitor.SuggestedPrice == 99,
    "live competitor price takes priority over history");
var suspiciousHistory = historyOnly with { Sales = new uint[] { 1, 95000, 100000, 105000, 1000000 }
    .Select(price => new MarketSale(false, price, 74, "Home", clock.AddDays(-1))).ToArray() };
Check(HistoryPrice(suspiciousHistory).Rejection == PriceRejection.UnusualHistoryPrice,
    "outlying history requires approval instead of automatic fallback");
foreach (var price in new[] { 24999u, 500001u })
{
    var result = HistoryPrice(suspiciousHistory with { Listings = [Listing(price,99)] });
    Check(result.CanApply && !result.UsedSalesFallback && result.SuggestedPrice == price - 1,
        $"eligible competitor at {price} bypasses sale-history review");
}
Check(PriceHistoryFallback.ShouldFetch(Live(),42,74,false,ownIds,clock), "complete empty live market starts history fallback");
Check(!PriceHistoryFallback.ShouldFetch(Live() with { Listings = [Listing(100,99)] },42,74,false,ownIds,clock), "competitors prevent remote fallback");
Check(!PriceHistoryFallback.ShouldFetch(Live() with { IsComplete = false },42,74,false,ownIds,clock), "incomplete live market cannot start history fallback");
var homeHistory = historyOnly with { Source = PriceSource.Universalis, Listings = [Listing(999999,99)] };
var combined = PriceHistoryFallback.Attach(Live(),homeHistory);
Check(combined.Source == PriceSource.Local && combined.Listings.Count == 0 && HistoryPrice(combined).SuggestedPrice == 59,
    "fallback uses remote history but never remote listings");
try { PriceHistoryFallback.Attach(Live(),homeHistory with { WorldId = 75 }); throw new Exception("Wrong world accepted"); }
catch (InvalidOperationException) { Check(true,"wrong-world history rejected"); }
try { PriceHistoryFallback.Attach(Live(),homeHistory with { DataCenterName = "Light" }); throw new Exception("DC history accepted"); }
catch (InvalidOperationException) { Check(true,"DC history cannot replace home-world history"); }
Check(PriceHistoryFallback.ShouldFetch(Live() with { Listings = [Listing(100,21)] },42,74,false,ownIds,clock),
    "own-retainer stock alone allows history fallback");
Check(PriceHistoryFallback.ShouldFetch(Live() with { Listings = [Listing(100,99) with { IsHq = true }] },42,74,false,ownIds,clock),
    "other quality does not block history fallback");
Check(!PriceHistoryFallback.ShouldFetch(Live() with { Listings = [Listing(100,0)] },42,74,false,ownIds,clock),
    "missing ownership cannot become empty-market fallback");
// Thinly listed items are compared with real sales before a price is applied.
{
    var sold = new uint[] { 1000, 1100, 1200 }.Select(price => new MarketSale(false, price, 74, "Home", clock.AddDays(-1))).ToArray();
    PriceProposal Thin(uint price, MarketSale[]? sales, int competitors = 1) => PriceCalculator.Calculate(
        historyOnly with { Sales = sales, Listings = Enumerable.Range(0, competitors).Select(i => Listing(price, (ulong)(200 + i))).ToList() },
        42, 74, false, ownIds, 1, clock, null, requireRecentSale: false, allowSalesFallback: true, checkThinMarket: true);
    var bait = Thin(10_000_033, sold);
    Check(!bait.CanApply && bait.Rejection == PriceRejection.FarAboveSales && bait.SuggestedPrice == 10_000_032 && bait.SaleHistoryMedian == 1100,
        "a lone bait listing is held for review");
    Check(Thin(2201, sold).CanApply, "exactly 200% of the median is allowed");
    Check(Thin(2202, sold).Rejection == PriceRejection.FarAboveSales, "just over 200% is held");
    Check(Thin(10_000_033, sold, 4).CanApply, "four competitors are not treated as a thin market");
    Check(Thin(100_001, []).Rejection == PriceRejection.FarAboveSales, "100,000 gil without sales is held");
    Check(Thin(100_000, []).CanApply, "99,999 gil without sales is allowed");
    Check(PriceHistoryFallback.ShouldFetch(Live() with { Listings = [Listing(100,99)] },42,74,false,ownIds,clock, checkThinMarket: true),
        "a thin market fetches sales history");
}
{
    var history = new GameSaleHistory();
    var sold = new[] { new MarketSale(false, 1100, 0, "Home", clock.AddDays(-1)) };
    history.Record(42, sold, clock);
    Check(history.TryGet(42, clock, out var seen) && seen.Count == 1, "game sale history for this request is used");
    Check(!history.TryGet(42, clock.AddSeconds(1), out _) && !history.TryGet(43, clock, out _), "older or other-item history is ignored");
    var attached = GameSaleHistory.Attach(Live(), sold);
    Check(attached.Source == PriceSource.Local && attached.MostRecentSaleAt == clock.AddDays(-1), "game history attaches to live listings");
}
{
    var declines = new ListingRunRejections();
    declines.Decline(42, false);
    declines.Clear();
    Check(declines.Declined(42, false) && !declines.Declined(42, true), "a declined item stays skipped between phases, per quality");
    declines.ForgetDeclined();
    Check(!declines.Declined(42, false), "a new run asks again");
}
{
    var fake = new FakeDesynthesis();
    var step = new DesynthesisStep(fake);
    var at = DateTimeOffset.UnixEpoch;
    step.Begin(at);
    for (var i = 0; i < 20 && step.IsRunning; i++) step.Update(at = at.AddSeconds(4));
    Check(step.Succeeded && string.Join(",", fake.Log) == "close,start,bell", "desynthesis leaves the bell, runs, then reopens it");
    fake = new FakeDesynthesis { Fail = true };
    step = new DesynthesisStep(fake);
    step.Begin(at);
    for (var i = 0; i < 20 && step.IsRunning; i++) step.Update(at = at.AddSeconds(4));
    Check(!step.Succeeded && !step.IsRunning && !fake.Log.Contains("bell"), "a failed desynthesis stops the sequence");
    Check(new PluginConfig().AutoDesynthesis, "automatic desynthesis is on by default");
}
{
    var broken = new[] { new BrokenPart(0, 6), new BrokenPart(2, 6) };
    Check(SubmarineRepairPlan.Shortfall(broken, 12) == 0, "exactly enough repair materials is enough");
    Check(SubmarineRepairPlan.Shortfall(broken, 7) == 5, "the missing materials are counted");
    Check(SubmarineRepairPlan.Shortfall([], 0) == 0, "nothing broken needs nothing");
    var at = DateTimeOffset.UnixEpoch.AddDays(1);
    DateTimeOffset? away = at.AddHours(1), back = at.AddHours(-1), docked = null;
    Check(!SubmarineRepairPlan.FleetFull([away, away, away, back, docked], at), "returned and idle vessels do not use a voyage slot");
    Check(SubmarineRepairPlan.FleetFull([away, away, away, away], at), "four voyages out fill the fleet");
}
{
    var seeded = new PluginConfig { DontVendorItemIds = [22500] };
    Check(seeded.SeedSalvageWhitelist() && seeded.RetainerSaleWhitelistItemIds.Count == 7 && !seeded.RetainerSaleWhitelistItemIds.Contains(22500),
        "salvage items are added once, except ones already protected from vendoring");
    seeded.RetainerSaleWhitelistItemIds.Clear();
    Check(!seeded.SeedSalvageWhitelist() && seeded.RetainerSaleWhitelistItemIds.Count == 0, "removed salvage items stay removed");
    Check(seeded.SeedVoyageExceptions() && seeded.ExcludedItemIds.Contains(10373) && seeded.ExcludedItemIds.Contains(10386), "voyage supplies are added to Exceptions");
    seeded.ExcludedItemIds.Remove(10386);
    Check(!seeded.SeedVoyageExceptions() && !seeded.ExcludedItemIds.Contains(10386), "removed voyage supplies stay removed");
}
{
    var live = new LiveMarketObservations();
    var own = new HashSet<ulong> { 21 };
    PriceSnapshot LiveSnap(params MarketListing[] rows) => new(42, 74, PriceSource.Local, clock, rows);
    live.Record(LiveSnap(new MarketListing(42, false, 10, 1, 21, false), new MarketListing(42, false, 300, 1, 55, false),
        new MarketListing(42, false, 250, 1, 56, true), new MarketListing(42, true, 5, 1, 57, false)), 42, false, own);
    Check(live.TryGet(74, 42, false, clock, out var lowestLive, out _) && lowestLive == 300,
        "live check ignores own, mannequin and other-quality listings");
    Check(!live.TryGet(74, 42, true, clock, out _, out _), "live check is per quality");
    live.Record(LiveSnap(new MarketListing(42, false, 10, 1, 21, false)), 42, false, own);
    Check(live.TryGet(74, 42, false, clock, out lowestLive, out _) && lowestLive == 0, "a live check with no competitor records no competing price");
    live.Record(LiveSnap(new MarketListing(42, false, 100, 1, 0, false)), 42, false, own);
    Check(live.TryGet(74, 42, false, clock, out lowestLive, out _) && lowestLive == 0, "unknown owner keeps the previous live observation");
    Check(!live.TryGet(74, 42, false, clock + LiveMarketObservations.MaximumAge + TimeSpan.FromMinutes(1), out _, out _), "old live checks expire");
    live.Record(new PriceSnapshot(42, 74, PriceSource.Universalis, clock, [new MarketListing(42, false, 1, 1, 60, false)]), 42, true, own);
    Check(!live.TryGet(74, 42, true, clock, out _, out _), "Universalis quotes are not recorded as live checks");
}
var runCache = new RunPriceCache();
var runKey = new PriceCacheKey(1,74,42,false,PriceSource.Local,"world");
runCache.Remember(runKey,historyOnly);
Check(runCache.TryGet(runKey,clock,null,out var cachedRunQuote) && ReferenceEquals(cachedRunQuote,historyOnly), "run cache reuses original completed quote");
Check(!runCache.TryGet(runKey with { IsHq = true },clock,null,out _), "run cache separates HQ from NQ");
Check(!runCache.TryGet(runKey with { ContentId = 2 },clock,null,out _), "run cache separates characters");
Check(!runCache.TryGet(runKey with { WorldId = 75 },clock,null,out _), "run cache separates worlds");
Check(!runCache.TryGet(runKey with { Source = PriceSource.Universalis, Scope = "dc:Light" },clock,null,out _), "run cache separates sources and scopes");
runCache.Remember(runKey,historyOnly with { IsComplete = false });
Check(runCache.TryGet(runKey,clock,null,out cachedRunQuote) && cachedRunQuote.IsComplete, "incomplete results cannot replace cached quote");
runCache.Remove(runKey);
Check(!runCache.TryGet(runKey,clock,null,out _), "explicit price recheck invalidates cached quote");
runCache.Remember(runKey,historyOnly);
Check(!runCache.TryGet(runKey,clock.AddMinutes(2),TimeSpan.FromMinutes(1),out _), "configured age limit invalidates run quote");
runCache.Remember(runKey,historyOnly);
runCache.Clear();
Check(!runCache.TryGet(runKey,clock,null,out _), "next automation session starts without prior quote");
var automationSummary = new AutomationRunSummary();
automationSummary.BeginPhase("New listings");
automationSummary.CacheHits = 3;
automationSummary.Listed = 2;
automationSummary.Skip("Price review declined", "Item A");
automationSummary.Skip("Price review declined", "Item B");
automationSummary.BeginPhase("Update existing listings");
automationSummary.Complete("Stopped", "Item dialog changed");
Check(automationSummary.Finished && automationSummary.Outcome == "Stopped" && automationSummary.Detail == "Item dialog changed",
    "stopped automation retains failure details");
Check(automationSummary.CacheHits == 3 && automationSummary.Listed == 2 && automationSummary.Phases.Count == 2,
    "automation summary retains counters and completed/active phases");
Check(automationSummary.SkipReasons["Price review declined"] == 2 && automationSummary.SkippedItems.Count == 2,
    "skip reasons are grouped with item details");
automationSummary.Complete("Completed", "late callback");
automationSummary.Skip("late skip");
Check(automationSummary.Outcome == "Stopped" && automationSummary.SkipReasons.Count == 1,
    "finished automation summary ignores repeated completion and late skips");
Check(new AutomationRunSummary().CacheHits == 0, "new automation summary starts with fresh counters");
var recoverySummary = new AutomationRunSummary();
var hqKey = runKey with { IsHq = true };
recoverySummary.SkipLookup(runKey, "Lookup failed", "Item A");
recoverySummary.SkipLookup(runKey, "Lookup failed", "Item A");
recoverySummary.SkipLookup(hqKey, "Lookup failed", "Item A");
recoverySummary.Skip("Price increase disabled", "Item A");
recoverySummary.ResolveLookup(runKey);
Check(recoverySummary.SkipReasons["Lookup failed"] == 1 && recoverySummary.SkippedItems.Count == 2,
    "later success clears matching lookup failures and preserves other quality and policy skips");
recoverySummary.ResolveLookup(hqKey);
Check(!recoverySummary.SkipReasons.ContainsKey("Lookup failed") && recoverySummary.SkippedItems.Count == 1,
    "last recovered lookup removes its grouped reason");
// Multi-character run: order of steps, against a scripted host.
{
    MultiCharacter Pick(ulong id, bool included = true) => new() { ContentId = id, Name = $"C{id}", World = "Zodiark", Included = included };
    DateTimeOffset at = DateTimeOffset.UnixEpoch;
    void Step(MultiCharacterRun run, int seconds = 6) { at = at.AddSeconds(seconds); run.Update(at); }

    var host = new FakeHost { ContentId = 2 };
    var run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2), Pick(3, false)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(!run.IsRunning && string.Join(",", host.Sequences) == "2,1", "current character runs first, unticked one is left out");
    Check(host.Switches == 1 && run.Status.Contains("2 of 2"), "only one relog is needed and both complete");

    host = new FakeHost { ContentId = 1, NoBell = 1 };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(string.Join(",", host.Sequences) == "2" && run.Status.Contains("no summoning bell"), "a character without a bell is skipped");

    host = new FakeHost { ContentId = 1, NoBell = 1, TravelEnabled = true };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(host.Trips == 1 && string.Join(",", host.Sequences) == "1", "travel reaches a bell and the sequence runs");

    host = new FakeHost { ContentId = 1, NoBell = 1, TravelEnabled = true, TravelOutcome = "vnavmesh is not installed or enabled" };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(string.Join(",", host.Sequences) == "2" && run.Status.Contains("vnavmesh"), "failed travel skips only that character");

    host = new FakeHost { ContentId = 1, NoBell = 1, TravelEnabled = true, TravelOutcome = null };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run, 60);
    Check(!run.IsRunning && run.Status.Contains("took too long"), "travel that never arrives is skipped");

    host = new FakeHost { ContentId = 1, FailSequence = true };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(!run.IsRunning && host.Switches == 0 && run.Status.Contains("Stopped on C1"), "a failed sequence ends the run before switching");

    host = new FakeHost { ContentId = 1, LoginAs = 9 };
    run = new MultiCharacterRun(host);
    run.Start([Pick(2)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run);
    Check(!run.IsRunning && host.Sequences.Count == 0 && run.Status.Contains("different character"), "an unexpected character stops the run");

    host = new FakeHost { ContentId = 1, LoginAs = 0 };
    run = new MultiCharacterRun(host);
    run.Start([Pick(2)], at);
    for (var i = 0; i < 40 && run.IsRunning; i++) Step(run, 30);
    Check(!run.IsRunning && run.Status.Contains("without logging in"), "a login that never arrives stops the run");

    host = new FakeHost { ContentId = 1 };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2), Pick(3, false)], at, Pick(3, false));
    for (var i = 0; i < 60 && run.IsRunning; i++) Step(run);
    Check(!run.IsRunning && host.ContentId == 3 && string.Join(",", host.Sequences) == "1,2", "the run finishes on the chosen character without running it");

    host = new FakeHost { ContentId = 1 };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1), Pick(2)], at, Pick(2));
    for (var i = 0; i < 60 && run.IsRunning; i++) Step(run);
    Check(host.Switches == 1 && host.ContentId == 2, "already on the finishing character, no extra login");

    host = new FakeHost { Missing = true };
    run = new MultiCharacterRun(host);
    run.Start([Pick(1)], at);
    Check(!run.IsRunning && run.Status.Contains("Lifestream"), "missing Lifestream blocks the start");

    var config = new PluginConfig { MultiCharacterEnabled = true, MultiCharacters = [Pick(1), Pick(1), Pick(0)] };
    config.Normalize();
    Check(config.MultiCharacters.Count == 1, "invalid and duplicate characters are dropped");
    Check(!SettingsBackup.Export(config)["Settings"]!.AsObject().ContainsKey("MultiCharacters"), "characters stay out of backups and profiles");
    Check(!new PluginConfig().MultiCharacterEnabled, "multi-character runs are off by default");
}
Console.WriteLine($"PASS: {checks} profile/persistence/Shift/listing checks");

// Regression: live ordinary Silver Piece listings must undercut across stack sizes;
// only set-only offers (mapped to OnMannequin by the native reader) are excluded.
{
    var now = DateTimeOffset.UtcNow;
    var rows = new MarketListing[] {
        new(5825, false, 1, 1, 90, true),
        new(5825, false, 500, 94, 91),
        new(5825, false, 500, 7, 92),
        new(5825, false, 895, 7, 93),
    };
    var snapshot = new PriceSnapshot(5825, 402, PriceSource.Local, now, rows);
    var proposal = PriceCalculator.Calculate(snapshot, 5825, 402, false, new HashSet<ulong>(), 1, now, null);
    Check(proposal.CanApply && proposal.LowestPrice == 500 && proposal.SuggestedPrice == 499 && proposal.MatchingListings == 3,
        "ordinary live listings undercut regardless of stack size while set-only offers remain excluded");
    Console.WriteLine("Silver Piece pricing regression passed.");
}

sealed class FakeHost : RetainerPricer.IMultiCharacterHost
{
    public bool SubmarinesRunning => false;
    public string SubmarineStatus => "";
    public string? StartSubmarines() => null;
    public void StopSubmarines(string reason) { }
    public ulong ContentId { get; set; }
    public ulong? LoginAs;
    public ulong NoBell;
    public bool FailSequence, Missing;
    public int Switches;
    public List<ulong> Sequences = [];
    public bool CharacterReady => ContentId != 0;
    public bool LifestreamBusy => Missing ? throw new InvalidOperationException() : false;
    public int ChangeCharacter(string name, string world) { Switches++; ContentId = LoginAs ?? ulong.Parse(name[1..]); return 0; }
    public string? BlockedReason => null;
    public bool RetainerPickerOpen { get; private set; }
    public bool BellInteraction => RetainerPickerOpen;
    public bool TryUseBell() { if (ContentId == NoBell) return false; RetainerPickerOpen = true; return true; }
    public void ClosePicker() => RetainerPickerOpen = false;
    public bool TravelEnabled { get; set; }
    public string? TravelOutcome = "";
    public int Trips;
    public string? Travel(DateTimeOffset now) { Trips++; if (TravelOutcome == "") { NoBell = 0; RetainerPickerOpen = true; } return TravelOutcome; }
    public void StopTravel() { }
    public string TravelStatus => "walking";
    public void StartSequence() { Sequences.Add(ContentId); if (!FailSequence) CompletedSequences++; }
    public bool SequenceRunning => false;
    public int CompletedSequences { get; private set; }
    public string SequenceStatus => "failed";
    public void CancelSequence(string reason) { }
}

sealed class FakeDesynthesis : RetainerPricer.IDesynthesisHost
{
    public bool Fail;
    public List<string> Log = [];
    public bool HasWork => true;
    public bool PickerOpen { get; private set; } = true;
    public bool AtBell => PickerOpen;
    public void ClosePicker() { Log.Add("close"); PickerOpen = false; }
    public bool TryUseBell() { Log.Add("bell"); PickerOpen = true; return true; }
    public void Start() { Log.Add("start"); Succeeded = !Fail; }
    public bool Running => false;
    public bool Succeeded { get; private set; }
    public string Status => "failed";
    public void Stop(string reason) { }
}
