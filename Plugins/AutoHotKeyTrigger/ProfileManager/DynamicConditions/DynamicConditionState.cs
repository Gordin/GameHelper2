// <copyright file="DynamicConditionState.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace AutoHotKeyTrigger.ProfileManager.DynamicConditions
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States;
    using ClickableTransparentOverlay.Win32;
    using AutoHotKeyTrigger.ProfileManager.DynamicConditions.Interface;
    using System.Linq.Dynamic.Core.CustomTypeProviders;
    using GameOffsets.Objects.Components;
    using GameHelper;
    using GameHelper.RemoteEnums.Entity;

    /// <summary>
    ///     The structure that can be queried using DynamicCondition
    /// </summary>
    [DynamicLinqType]
    public class DynamicConditionState : IDynamicConditionState
    {
        private readonly Actor? gloryActor;
        private IReadOnlyDictionary<string, Actor.SkillGlory>? glory;

        // DynamicConditionState is shared across rules for one update. Read only on first use.
        private Actor.SkillGlory? FindGlory(string id)
        {
            this.glory ??= this.gloryActor?.ReadGloryBySkillId();
            return this.glory != null && this.glory.TryGetValue(id, out var skill) ? skill : null;
        }

        public bool GloryReady(string id) => this.FindGlory(id)?.IsReady == true;

        public int? GloryCurrent(string id) => this.FindGlory(id)?.Current;

        public int? GloryRequired(string id) => this.FindGlory(id)?.Required;

        private readonly Lazy<NearbyMonsterInfo> nearbyMonsterInfo = null!;
        private readonly Dictionary<(string, int), bool> statusGroupCache = new();
        private static readonly string[] BuiltInFrozenEffectIds = { "frozen", "frozen_8A", "cold_damage_and_freeze" };

        /// <summary>
        ///     Creates a new instance
        /// </summary>
        /// <param name="state">State to build the structure from</param>
        public DynamicConditionState(InGameState state)
        {
            if (state != null)
            {
                var player = state.CurrentAreaInstance.Player;
                if (player.TryGetComponent<Buffs>(out var playerBuffs))
                {
                    this.PlayerBuffs = new BuffDictionary(playerBuffs.StatusEffects);
                    this.PlayerAilments = JsonDataHelper.StatusEffectGroups
                                                  .Where(x => x.Value.Any(this.PlayerBuffs.Has))
                                                  .Select(x => x.Key).ToHashSet();
                }

                if (player.TryGetComponent<Actor>(out var actorComponent))
                {
                    this.gloryActor = actorComponent;
                    this.PlayerAnimation = (int)actorComponent.Animation;
                    this.PlayerSkillIsUseable = actorComponent.IsSkillUsable;
                    this.MinionCommandSkillIsUsable = actorComponent.UsableMinionCommandSkills;
                    this.DeployedObjectsCount = actorComponent.DeployedEntities;
                    this.ActiveSkills = actorComponent.ActiveSkills;
                }

                if (player.TryGetComponent<Life>(out var lifeComponent))
                {
                    this.PlayerVitals = new VitalsInfo(lifeComponent);
                }

                if (player.TryGetComponent<Stats>(out var statsComp))
                {
                    this.PlayerFirstWeaponSetActive = statsComp.CurrentWeaponIndex == 0;
                    this.PlayerSecondWeaponSetActive = statsComp.CurrentWeaponIndex == 1;
                    this.PlayerIsShapeShifted = statsComp.IsInShapeshiftedForm;
                }
                else
                {
                    this.PlayerFirstWeaponSetActive = false;
                    this.PlayerSecondWeaponSetActive = false;
                    this.PlayerIsShapeShifted = false;
                }

                this.Flasks = new FlasksInfo(state);
                this.nearbyMonsterInfo = new Lazy<NearbyMonsterInfo>(() => new NearbyMonsterInfo(state));
            }
        }

        /// <summary>
        ///     The buff list
        /// </summary>
        public IBuffDictionary PlayerBuffs { get; } = null!;

        /// <summary>
        ///     The current animation
        /// </summary>
        public int PlayerAnimation { get; }

        /// <summary>
        ///     The player skill useability status.
        /// </summary>
        public HashSet<string> PlayerSkillIsUseable { get; } = new();

        /// <summary>
        ///     The names of minion "command" skills usable on at least one summoned minion.
        /// </summary>
        public HashSet<string> MinionCommandSkillIsUsable { get; } = new();

        /// <summary>
        ///   The player skill details are in this structure.
        /// </summary>
        public Dictionary<string, ActiveSkillDetails> ActiveSkills { get; } = new();

        /// <summary>
        ///     The objects deployed by the player, indexed by object-type id (absent ids read as 0).
        /// </summary>
        public DeployedObjectCounter DeployedObjectsCount { get; } = new();

        /// <summary>
        ///     The ailment list
        /// </summary>
        public IReadOnlyCollection<string> PlayerAilments { get; } = new List<string>();

        /// <summary>
        ///     The vitals information
        /// </summary>
        public IVitalsInfo PlayerVitals { get; } = null!;

        /// <summary>
        ///     The flask information
        /// </summary>
        public IFlasksInfo Flasks { get; } = null!;

        /// <summary>
        ///     Calculates the number of nearby monsters given a rarity selector in the outer circle.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <returns></returns>
        public int MonsterCount(MonsterRarity rarity) =>
            this.nearbyMonsterInfo.Value.GetMonsterCount(rarity, MonsterNearbyZones.OuterCircle);

        /// <summary>
        ///     Calculates the number of nearby monsters given a rarity selector
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="zone">circle in which the monster exists</param>
        /// <returns></returns>
        public int MonsterCount(MonsterRarity rarity, MonsterNearbyZones zone) =>
            this.nearbyMonsterInfo.Value.GetMonsterCount(rarity, zone);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently undamageable
        ///     (in an invulnerability phase) in the outer circle.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <returns></returns>
        public int UndamageableMonsterCount(MonsterRarity rarity) =>
            this.nearbyMonsterInfo.Value.GetUndamageableMonsterCount(rarity, MonsterNearbyZones.OuterCircle);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently undamageable
        ///     (in an invulnerability phase).
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="zone">circle in which the monster exists</param>
        /// <returns></returns>
        public int UndamageableMonsterCount(MonsterRarity rarity, MonsterNearbyZones zone) =>
            this.nearbyMonsterInfo.Value.GetUndamageableMonsterCount(rarity, zone);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently damageable
        ///     (i.e. NOT in an invulnerability phase) in the outer circle.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <returns></returns>
        public int DamageableMonsterCount(MonsterRarity rarity) =>
            this.MonsterCount(rarity) - this.UndamageableMonsterCount(rarity);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently damageable
        ///     (i.e. NOT in an invulnerability phase).
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="zone">circle in which the monster exists</param>
        /// <returns></returns>
        public int DamageableMonsterCount(MonsterRarity rarity, MonsterNearbyZones zone) =>
            this.MonsterCount(rarity, zone) - this.UndamageableMonsterCount(rarity, zone);

        /// <summary>
        ///     Counts nearby monsters of the given rarity within an explicit distance, ignoring the
        ///     configured inner/outer circle. Distance is in the same units as those circles and can
        ///     reach the network bubble (~150); monsters beyond that are not loaded by the game.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="maxDistance">Maximum distance from the player</param>
        /// <returns></returns>
        public int MonsterCountInRange(MonsterRarity rarity, int maxDistance) =>
            this.nearbyMonsterInfo.Value.GetMonsterCountInRange(rarity, maxDistance);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently undamageable
        ///     (in an invulnerability phase) within an explicit distance.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="maxDistance">Maximum distance from the player</param>
        /// <returns></returns>
        public int UndamageableMonsterCountInRange(MonsterRarity rarity, int maxDistance) =>
            this.nearbyMonsterInfo.Value.GetUndamageableMonsterCountInRange(rarity, maxDistance);

        /// <summary>
        ///     Counts nearby monsters of the given rarity that are currently damageable
        ///     (i.e. NOT in an invulnerability phase) within an explicit distance.
        /// </summary>
        /// <param name="rarity">The rarity selector for monster search</param>
        /// <param name="maxDistance">Maximum distance from the player</param>
        /// <returns></returns>
        public int DamageableMonsterCountInRange(MonsterRarity rarity, int maxDistance) =>
            this.MonsterCountInRange(rarity, maxDistance) - this.UndamageableMonsterCountInRange(rarity, maxDistance);

        /// <summary>
        ///     Counts nearby corpses (dead monsters) of the given rarity in the outer circle.
        /// </summary>
        /// <param name="rarity">The rarity selector for corpse search</param>
        /// <returns></returns>
        public int CorpseCount(MonsterRarity rarity) =>
            this.nearbyMonsterInfo.Value.GetCorpseCount(rarity, MonsterNearbyZones.OuterCircle);

        /// <summary>
        ///     Counts nearby corpses (dead monsters) of the given rarity.
        /// </summary>
        /// <param name="rarity">The rarity selector for corpse search</param>
        /// <param name="zone">circle in which the corpse exists</param>
        /// <returns></returns>
        public int CorpseCount(MonsterRarity rarity, MonsterNearbyZones zone) =>
            this.nearbyMonsterInfo.Value.GetCorpseCount(rarity, zone);

        /// <summary>
        ///     Counts nearby corpses (dead monsters) of the given rarity within an explicit distance.
        /// </summary>
        /// <param name="rarity">The rarity selector for corpse search</param>
        /// <param name="maxDistance">Maximum distance from the player</param>
        /// <returns></returns>
        public int CorpseCountInRange(MonsterRarity rarity, int maxDistance) =>
            this.nearbyMonsterInfo.Value.GetCorpseCountInRange(rarity, maxDistance);

        /// <summary>
        ///     Number of friendly nearby monsters in the inner circle.
        /// </summary>
        public int InnerCircleFriendlyMonsterCount =>
            this.nearbyMonsterInfo.Value.FriendlyCount[0];

        /// <summary>
        ///     Number of friendly nearby monsters in the outer circle.
        /// </summary>
        public int OuterCircleFriendlyMonsterCount =>
            this.nearbyMonsterInfo.Value.FriendlyCount[1];

        /// <summary>
        ///     For backword compatibility reasons: <inheritdoc cref="OuterCircleFriendlyMonsterCount"/>
        /// </summary>
        public int FriendlyMonsterCount => this.OuterCircleFriendlyMonsterCount;

        /// <summary>
        ///     Gets the value indicating if first weapon set is active or not.
        /// </summary>
        public bool PlayerFirstWeaponSetActive { get; }

        /// <summary>
        ///     Gets the value indicating if second weapon set is active or not.
        /// </summary>
        public bool PlayerSecondWeaponSetActive { get; }

        /// <summary>
        ///     Gets the value indicating if player is shapeshifted or not.
        /// </summary>
        public bool PlayerIsShapeShifted { get; }

        /// <summary>
        ///     Capture the key press event
        /// </summary>
        public bool IsKeyPressedForAction(VK vk) => Utils.IsKeyPressed(vk);

        /// <summary>
        ///     Returns true if any living hostile monster has a status effect belonging to the
        ///     specified group in StatusEffectGroup.json (no distance limit).
        /// </summary>
        /// <param name="groupName">Key from StatusEffectGroup.json (e.g. "Frozen").</param>
        /// <returns>True if a matching monster is found.</returns>
        public bool AnyNearbyMonsterHasStatusGroup(string groupName) =>
            this.AnyNearbyMonsterHasStatusGroup(groupName, 0);

        /// <summary>
        ///     Returns true if any living hostile monster within maxDistance has a status effect
        ///     belonging to the specified group in StatusEffectGroup.json. Results are cached for
        ///     the lifetime of this state object (one frame).
        /// </summary>
        /// <param name="groupName">Key from StatusEffectGroup.json (e.g. "Frozen").</param>
        /// <param name="maxDistance">Maximum distance from the player, same units as the
        ///     inner/outer circle (0 = unlimited).</param>
        /// <returns>True if a matching monster is found.</returns>
        public bool AnyNearbyMonsterHasStatusGroup(string groupName, int maxDistance)
        {
            var cacheKey = (groupName, maxDistance);
            if (this.statusGroupCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var result = JsonDataHelper.StatusEffectGroups.TryGetValue(groupName, out var effectIds) &&
                         effectIds.Count > 0 &&
                         ScanMonstersForEffects(effectIds, maxDistance);
            this.statusGroupCache[cacheKey] = result;
            return result;
        }

        /// <summary>
        ///     Returns true if any living hostile monster is frozen (no distance limit).
        /// </summary>
        /// <returns>True if a frozen monster is found.</returns>
        public bool AnyNearbyMonsterFrozen() => this.AnyNearbyMonsterFrozen(0);

        /// <summary>
        ///     Returns true if any living hostile monster within maxDistance is frozen. Always
        ///     checks the built-in freeze buff ids (including <c>frozen_8A</c>) in addition to
        ///     whatever the "Frozen" group in StatusEffectGroup.json contains, so it keeps
        ///     working even if the JSON is edited or fails to list them.
        /// </summary>
        /// <param name="maxDistance">Maximum distance from the player, same units as the
        ///     inner/outer circle (0 = unlimited).</param>
        /// <returns>True if a frozen monster is found.</returns>
        public bool AnyNearbyMonsterFrozen(int maxDistance)
        {
            var cacheKey = ("\0frozen", maxDistance);
            if (this.statusGroupCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var result = ScanMonstersForEffects(GetFrozenEffectIds(), maxDistance);
            this.statusGroupCache[cacheKey] = result;
            return result;
        }

        /// <summary>
        ///     Returns true if the monster currently under the mouse cursor has a status effect
        ///     belonging to the specified group in StatusEffectGroup.json. False when nothing
        ///     is hovered, or when the hovered entity is not a living hostile monster.
        /// </summary>
        /// <param name="groupName">Key from StatusEffectGroup.json (e.g. "Frozen").</param>
        /// <returns>True if the hovered monster has a matching status effect.</returns>
        public bool MouseOverEntityHasStatusGroup(string groupName)
        {
            var cacheKey = ("\0mouse:" + groupName, 0);
            if (this.statusGroupCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var result = JsonDataHelper.StatusEffectGroups.TryGetValue(groupName, out var effectIds) &&
                         effectIds.Count > 0 &&
                         HoveredMonsterHasEffects(effectIds);
            this.statusGroupCache[cacheKey] = result;
            return result;
        }

        /// <summary>
        ///     Returns true if the monster currently under the mouse cursor is frozen. Always
        ///     checks the built-in freeze buff ids (including <c>frozen_8A</c>) in addition to
        ///     the "Frozen" group in StatusEffectGroup.json.
        /// </summary>
        /// <returns>True if the hovered monster is frozen.</returns>
        public bool MouseOverEntityFrozen()
        {
            var cacheKey = ("\0mousefrozen", 0);
            if (this.statusGroupCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var result = HoveredMonsterHasEffects(GetFrozenEffectIds());
            this.statusGroupCache[cacheKey] = result;
            return result;
        }

        private static List<string> GetFrozenEffectIds()
        {
            var ids = new List<string>(BuiltInFrozenEffectIds);
            if (JsonDataHelper.StatusEffectGroups.TryGetValue("Frozen", out var configured))
            {
                ids.AddRange(configured);
            }

            return ids;
        }

        /// <summary>
        ///     Case-insensitive match against the buff ids, plus the same lookup the player buff
        ///     dictionary uses (<see cref="BuffDictionary.Has"/>) so both agree on what a match is.
        /// </summary>
        private static bool BuffsMatchAny(Buffs buffs, IEnumerable<string> effectIds)
        {
            var effectSet = effectIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (buffs.StatusEffects.Keys.Any(effectSet.Contains))
            {
                return true;
            }

            var dictionary = new BuffDictionary(buffs.StatusEffects);
            return effectSet.Any(dictionary.Has);
        }

        private static bool HoveredMonsterHasEffects(IEnumerable<string> effectIds)
        {
            var inGameState = Core.States?.InGameStateObject;
            if (inGameState == null)
            {
                return false;
            }

            var hovered = inGameState.MouseOverEntity;
            if (!hovered.IsValid ||
                hovered.EntityType != EntityTypes.Monster ||
                hovered.EntityState == EntityStates.MonsterFriendly)
            {
                return false;
            }

            if (!hovered.TryGetComponent<Life>(out var life) || !life.IsAlive)
            {
                return false;
            }

            return hovered.TryGetComponent<Buffs>(out var buffs) && BuffsMatchAny(buffs, effectIds);
        }

        private static bool ScanMonstersForEffects(IEnumerable<string> effectIds, int maxDistance)
        {
            var area = Core.States?.InGameStateObject?.CurrentAreaInstance;
            var player = area?.Player;
            if (area == null || player == null)
            {
                return false;
            }

            foreach (var entity in area.AwakeEntities.Values)
            {
                if (entity.EntityType != EntityTypes.Monster ||
                    entity.EntityState == EntityStates.PinnacleBossHidden ||
                    entity.EntityState == EntityStates.MonsterFriendly)
                {
                    continue;
                }

                if (maxDistance > 0 && entity.DistanceFrom(player) > maxDistance)
                {
                    continue;
                }

                if (!entity.TryGetComponent<Life>(out var life) || !life.IsAlive)
                {
                    continue;
                }

                if (entity.TryGetComponent<Buffs>(out var buffs) && BuffsMatchAny(buffs, effectIds))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
