namespace RetainerPricer;

/// <summary>
/// Which voyage sector unlocks which: visiting the "from" sector unlocks the key sector. Keys are SubmarineExploration
/// row IDs. 9000 = unlocked from the start, 9876 = unlock source unknown, 9999 = map header (not a sector).
/// The table is game data as compiled by SubmarineTracker (MIT, (c) 2023 Infi) and shipped in AutoRetainer
/// (BSD-3-Clause, (c) 2023 Puni.sh); retyped here in a compact form.
/// </summary>
internal static class SubmarineUnlocks
{
    public const uint Start = 9000, Unknown = 9876, MapHeader = 9999;

    public readonly record struct UnlockedFrom(uint From, bool UnlocksSubmarineSlot, bool UnlocksMap);

    // (sector, from, flag): flag 1 = unlocks a submersible slot, 2 = unlocks the next sea.
    private static readonly (uint Sector, uint From, int Flag)[] Rows =
    [
        (0, 9999, 0), (1, 9000, 0), (2, 9000, 0), (3, 1, 0), (4, 2, 0), (5, 2, 0), (6, 3, 0), (7, 4, 0), (8, 7, 0), (9, 5, 0),
        (10, 5, 1), (11, 9, 0), (12, 8, 0), (13, 8, 0), (14, 10, 0), (15, 14, 1), (16, 11, 0), (17, 16, 0), (18, 12, 0),
        (19, 15, 0), (20, 19, 1), (21, 19, 0), (22, 21, 0), (23, 14, 0), (24, 23, 0), (25, 20, 0), (26, 25, 0), (27, 26, 0),
        (28, 27, 0), (29, 27, 0), (30, 28, 2),
        (31, 9999, 0), (32, 30, 0), (33, 32, 0), (34, 33, 0), (35, 34, 0), (36, 35, 0), (37, 34, 0), (38, 37, 0), (39, 38, 0),
        (40, 38, 0), (41, 40, 0), (42, 39, 0), (43, 42, 0), (44, 40, 0), (45, 41, 0), (46, 45, 0), (47, 43, 0), (48, 36, 0),
        (49, 47, 2), (50, 45, 0), (51, 42, 0),
        (52, 9999, 0), (53, 49, 0), (54, 53, 0), (55, 53, 0), (56, 55, 0), (57, 55, 0), (58, 56, 0), (59, 57, 0), (60, 57, 0),
        (61, 59, 0), (62, 59, 0), (63, 61, 0), (64, 61, 0), (65, 62, 0), (66, 65, 0), (67, 64, 0), (68, 66, 0), (69, 64, 0),
        (70, 65, 0), (71, 69, 0), (72, 70, 2),
        (73, 9999, 0), (74, 72, 0), (75, 74, 0), (76, 74, 0), (77, 76, 0), (78, 75, 0), (79, 75, 0), (80, 76, 0), (81, 77, 0),
        (82, 81, 0), (83, 79, 0), (84, 83, 0), (85, 83, 0), (86, 81, 0), (87, 82, 0), (88, 84, 0), (89, 85, 0), (90, 87, 0),
        (91, 88, 0), (92, 88, 0), (93, 89, 2),
        (94, 9999, 0), (95, 93, 0), (96, 95, 0), (97, 95, 0), (98, 96, 0), (99, 97, 0), (100, 96, 0), (101, 97, 0),
        (102, 101, 0), (103, 98, 0), (104, 100, 0), (105, 101, 0), (106, 104, 0), (107, 105, 0), (108, 106, 0),
        (109, 107, 0), (110, 103, 0), (111, 106, 0), (112, 109, 0), (113, 108, 0), (114, 111, 2),
        (115, 9999, 0), (116, 114, 0), (117, 116, 0), (118, 116, 0), (119, 117, 0), (120, 118, 0), (121, 117, 0),
        (122, 118, 0), (123, 122, 0), (124, 121, 0), (125, 122, 0), (126, 123, 0), (127, 124, 0), (128, 124, 0),
        (129, 128, 0), (130, 127, 0), (131, 129, 0), (132, 127, 0), (133, 129, 0), (134, 132, 0), (135, 133, 2),
        (136, 9999, 0), (137, 135, 0), (138, 137, 0), (139, 137, 0), (140, 139, 0), (141, 138, 0), (142, 140, 0),
        (143, 142, 0), (144, 143, 0), (145, 141, 0), (146, 9876, 0), (147, 144, 0), (148, 9876, 0), (149, 144, 0),
    ];

    public static readonly IReadOnlyDictionary<uint, UnlockedFrom> Table =
        Rows.ToDictionary(row => row.Sector, row => new UnlockedFrom(row.From, row.Flag == 1, row.Flag == 2));

    /// <summary>
    /// The sector to visit next to unlock something: the unlock source of a locked sector whose source is already
    /// unlocked. Submersible slots come first, then the next sea, then the lowest sector ID. Null when nothing is left
    /// or nothing reachable fits the rank.
    /// </summary>
    public static uint? NextTarget(Func<uint, bool> isUnlocked, Func<uint, bool> rankAllows) =>
        NextTargets(isUnlocked, rankAllows) is { Count: > 0 } targets ? targets[0] : null;

    /// <summary>Every sector worth visiting to unlock something, most important first, without repeats.</summary>
    public static IReadOnlyList<uint> NextTargets(Func<uint, bool> isUnlocked, Func<uint, bool> rankAllows) =>
        Table
            .Where(pair => pair.Value.From is not (Start or Unknown or MapHeader) && !isUnlocked(pair.Key) &&
                isUnlocked(pair.Value.From) && rankAllows(pair.Value.From))
            .OrderByDescending(pair => pair.Value.UnlocksSubmarineSlot)
            .ThenByDescending(pair => pair.Value.UnlocksMap)
            .ThenBy(pair => pair.Key)
            .Select(pair => pair.Value.From).Distinct().ToArray();
}
