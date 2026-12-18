/* Native application model for the CharacterSaveData benchmark.
 * This is a fixed-schema consumer of yyjson's public C API, separate from the
 * DOM-only timers. It owns its UTF-8 strings, lists and indexed dictionaries. */
#ifndef LUMINPACK_CHARACTER_SAVE_H
#define LUMINPACK_CHARACTER_SAVE_H

#include <float.h>
#include <limits.h>
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include "yyjson.h"

typedef struct {
    unsigned char *memory;
    size_t capacity, used;
} save_arena;

/* One reusable allocation per benchmark instance. Each read constructs a new
 * object graph without borrowing a single key or string from the source DOM. */
static void *save_take(save_arena *arena, size_t count, size_t width) {
    typedef union { void *p; int64_t i; size_t n; float x; } save_alignment;
    size_t alignment = _Alignof(save_alignment);
    size_t padding = (alignment - arena->used % alignment) % alignment;
    size_t available = arena->capacity - arena->used;
    if (padding > available || count > (available - padding) / width) return NULL;
    size_t start = arena->used + padding;
    arena->used = start + count * width;
    return arena->memory + start;
}

typedef int32_t save_I32;
typedef int64_t save_I64;
typedef float save_F32;
typedef bool save_Bool;
typedef struct { const char *bytes; size_t length; } save_Text;

static inline bool read_I64(save_arena *a, yyjson_val *v, save_I64 *out) {
    (void)a;
    if (!yyjson_is_int(v) || (yyjson_is_uint(v) && yyjson_get_uint(v) > INT64_MAX)) return false;
    *out = yyjson_get_sint(v);
    return true;
}
static inline bool read_I32(save_arena *a, yyjson_val *v, save_I32 *out) {
    int64_t n;
    if (!read_I64(a, v, &n) || n < INT32_MIN || n > INT32_MAX) return false;
    *out = (int32_t)n;
    return true;
}
static inline bool read_F32(save_arena *a, yyjson_val *v, save_F32 *out) {
    (void)a;
    if (!yyjson_is_num(v)) return false;
    double n = yyjson_get_num(v);
    if (!(n >= -FLT_MAX && n <= FLT_MAX)) return false;
    *out = (float)n;
    return true;
}
static inline bool read_Bool(save_arena *a, yyjson_val *v, save_Bool *out) {
    (void)a;
    if (!yyjson_is_bool(v)) return false;
    *out = yyjson_get_bool(v);
    return true;
}
static inline bool read_Text(save_arena *a, yyjson_val *v, save_Text *out) {
    if (yyjson_is_null(v)) {
        out->bytes = NULL;
        out->length = 0;
        return true;
    }
    if (!yyjson_is_str(v)) return false;
    size_t length = yyjson_get_len(v);
    if (length == SIZE_MAX) return false;
    char *text = (char *)save_take(a, length + 1, 1);
    if (!text) return false;
    memcpy(text, yyjson_get_str(v), length);
    text[length] = 0;
    out->bytes = text;
    out->length = length;
    return true;
}
static inline yyjson_mut_val *write_I32(yyjson_mut_doc *doc, const save_I32 *v) {
    return yyjson_mut_sint(doc, *v);
}
static inline yyjson_mut_val *write_I64(yyjson_mut_doc *doc, const save_I64 *v) {
    return yyjson_mut_sint(doc, *v);
}
static inline yyjson_mut_val *write_F32(yyjson_mut_doc *doc, const save_F32 *v) {
    yyjson_mut_val *number = yyjson_mut_real(doc, *v);
    if (!yyjson_mut_set_fp_to_float(number, true)) return NULL;
    return number;
}
static inline yyjson_mut_val *write_Bool(yyjson_mut_doc *doc, const save_Bool *v) {
    return yyjson_mut_bool(doc, *v);
}
static inline yyjson_mut_val *write_Text(yyjson_mut_doc *doc, const save_Text *v) {
    return v->bytes ? yyjson_mut_strn(doc, v->bytes, v->length) : yyjson_mut_null(doc);
}

/* Only compile-time ASCII property names use the no-escape flag. */
static inline bool save_field(yyjson_mut_doc *doc, yyjson_mut_val *obj, const char *name,
                              size_t length, yyjson_mut_val *value) {
    yyjson_mut_val *key = yyjson_mut_strn(doc, name, length);
    return value && yyjson_mut_set_str_noesc(key, true) && yyjson_mut_obj_add(obj, key, value);
}

#define SAVE_ARRAY(Name, Elem) \
    typedef struct { size_t count; save_##Elem *items; } save_##Name; \
    static bool read_##Name(save_arena *a, yyjson_val *v, save_##Name *out) { \
        if (!yyjson_is_arr(v)) return false; \
        out->count = yyjson_arr_size(v); \
        out->items = save_take(a, out->count, sizeof(*out->items)); \
        if (!out->items) return false; \
        size_t i, size; \
        yyjson_val *item; \
        yyjson_arr_foreach(v, i, size, item) { \
            if (!read_##Elem(a, item, &out->items[i])) return false; \
        } \
        return true; \
    } \
    static yyjson_mut_val *write_##Name(yyjson_mut_doc *doc, const save_##Name *v) { \
        yyjson_mut_val *arr = yyjson_mut_arr(doc); \
        if (!arr) return NULL; \
        for (size_t i = 0; i < v->count; ++i) { \
            if (!yyjson_mut_arr_append(arr, write_##Elem(doc, &v->items[i]))) return NULL; \
        } \
        return arr; \
    }

SAVE_ARRAY(Integers, I32)
SAVE_ARRAY(Titles, Text)

/* Keep insertion order for writing and a separate open-addressed index for
 * lookup. The fixture has unique keys. Reject duplicates and missing values. */
typedef struct { int32_t key, value; } save_level;
typedef struct { save_Text key; int64_t value; } save_record;
typedef struct { size_t count, mask, *slots; save_level *entries; } save_Levels;
typedef struct { size_t count, mask, *slots; save_record *entries; } save_Records;

static size_t *save_index(save_arena *a, size_t count, size_t *mask) {
    size_t capacity = 2;
    while (capacity / 2 < count) {
        if (capacity > SIZE_MAX / 2) return NULL;
        capacity *= 2;
    }
    size_t *slots = save_take(a, capacity, sizeof(size_t));
    if (slots) memset(slots, 0, capacity * sizeof(size_t));
    *mask = capacity - 1;
    return slots;
}

static bool read_Levels(save_arena *a, yyjson_val *v, save_Levels *out) {
    if (!yyjson_is_arr(v)) return false;
    out->count = yyjson_arr_size(v);
    out->entries = save_take(a, out->count, sizeof(save_level));
    out->slots = save_index(a, out->count, &out->mask);
    if (!out->entries || !out->slots) return false;
    size_t i, size;
    yyjson_val *entry;
    yyjson_arr_foreach(v, i, size, entry) {
        save_level *e = &out->entries[i];
        if (yyjson_arr_size(entry) != 2 || !read_I32(a, yyjson_arr_get_first(entry), &e->key) ||
            !read_I32(a, yyjson_arr_get_last(entry), &e->value)) return false;
        size_t slot = (uint32_t)e->key & out->mask;
        while (out->slots[slot]) {
            if (out->entries[out->slots[slot] - 1].key == e->key) return false;
            slot = (slot + 1) & out->mask;
        }
        out->slots[slot] = i + 1;
    }
    return true;
}

static yyjson_mut_val *write_Levels(yyjson_mut_doc *doc, const save_Levels *v) {
    yyjson_mut_val *arr = yyjson_mut_arr(doc);
    if (!arr) return NULL;
    for (size_t i = 0; i < v->count; ++i) {
        const save_level *e = &v->entries[i];
        yyjson_mut_val *pair = yyjson_mut_arr(doc);
        if (!pair || !yyjson_mut_arr_append(pair, write_I32(doc, &e->key)) ||
            !yyjson_mut_arr_append(pair, write_I32(doc, &e->value)) ||
            !yyjson_mut_arr_append(arr, pair)) return NULL;
    }
    return arr;
}

static bool read_Records(save_arena *a, yyjson_val *v, save_Records *out) {
    if (!yyjson_is_obj(v)) return false;
    out->count = yyjson_obj_size(v);
    out->entries = save_take(a, out->count, sizeof(save_record));
    out->slots = save_index(a, out->count, &out->mask);
    if (!out->entries || !out->slots) return false;
    size_t i, size;
    yyjson_val *key, *value;
    yyjson_obj_foreach(v, i, size, key, value) {
        save_record *e = &out->entries[i];
        if (!read_Text(a, key, &e->key) || !e->key.bytes || !read_I64(a, value, &e->value)) return false;
        uint32_t hash = 2166136261u;
        for (size_t j = 0; j < e->key.length; ++j) hash = (hash ^ (uint8_t)e->key.bytes[j]) * 16777619u;
        size_t slot = hash & out->mask;
        while (out->slots[slot]) {
            save_Text other = out->entries[out->slots[slot] - 1].key;
            if (other.length == e->key.length && !memcmp(other.bytes, e->key.bytes, other.length)) return false;
            slot = (slot + 1) & out->mask;
        }
        out->slots[slot] = i + 1;
    }
    return true;
}

static yyjson_mut_val *write_Records(yyjson_mut_doc *doc, const save_Records *v) {
    yyjson_mut_val *obj = yyjson_mut_obj(doc);
    if (!obj) return NULL;
    for (size_t i = 0; i < v->count; ++i) {
        const save_record *e = &v->entries[i];
        yyjson_mut_val *key = write_Text(doc, &e->key);
        if (!key || !yyjson_mut_obj_add(obj, key, write_I64(doc, &e->value))) return NULL;
    }
    return obj;
}

/* Each field list generates a concrete C struct and both directions of its
 * mapping. The public object iterator first tries the next key, then searches
 * the object on a miss. Validate every name, count and scalar type. */
#define SAVE_MEMBER(Type, Field) save_##Type Field;
#define SAVE_COUNT(Type, Field) + 1
#define SAVE_READ(Type, Field) \
    if (!read_##Type(a, yyjson_obj_iter_getn(&it, #Field, sizeof(#Field) - 1), &out->Field)) return false;
#define SAVE_WRITE(Type, Field) \
    if (!save_field(doc, obj, #Field, sizeof(#Field) - 1, write_##Type(doc, &v->Field))) return NULL;
#define SAVE_OBJECT(Name, Fields) \
    typedef struct { Fields(SAVE_MEMBER) } save_##Name; \
    static bool read_##Name(save_arena *a, yyjson_val *v, save_##Name *out) { \
        if (yyjson_obj_size(v) != (0 Fields(SAVE_COUNT))) return false; \
        yyjson_obj_iter it = yyjson_obj_iter_with(v); \
        Fields(SAVE_READ) \
        return true; \
    } \
    static yyjson_mut_val *write_##Name(yyjson_mut_doc *doc, const save_##Name *v) { \
        yyjson_mut_val *obj = yyjson_mut_obj(doc); \
        if (!obj) return NULL; \
        Fields(SAVE_WRITE) \
        return obj; \
    }

/* The discriminator is the 32-bit FNV-1a hash of the canonical UTF-8 type
 * name in LuminPackBenchmark. The payload is an actual C tagged union. */
#define SAVE_VARIANT(Type, Tag) save_##Type Type;
#define SAVE_DECODE_CASE(Type, Tag) case Tag: return read_##Type(a, payload, &out->value.Type);
#define SAVE_ENCODE_CASE(Type, Tag) case Tag: payload = write_##Type(doc, &v->value.Type); break;
#define SAVE_UNION(Name, Cases) \
    typedef struct { uint32_t tag; union { Cases(SAVE_VARIANT) } value; } save_##Name; \
    static bool read_##Name(save_arena *a, yyjson_val *v, save_##Name *out) { \
        if (yyjson_obj_size(v) != 2) return false; \
        yyjson_obj_iter it = yyjson_obj_iter_with(v); \
        yyjson_val *tag = yyjson_obj_iter_getn(&it, "$type", 5); \
        yyjson_val *payload = yyjson_obj_iter_getn(&it, "$value", 6); \
        if (!yyjson_is_uint(tag) || yyjson_get_uint(tag) > UINT32_MAX) return false; \
        out->tag = (uint32_t)yyjson_get_uint(tag); \
        switch (out->tag) { Cases(SAVE_DECODE_CASE) default: return false; } \
    } \
    static yyjson_mut_val *write_##Name(yyjson_mut_doc *doc, const save_##Name *v) { \
        yyjson_mut_val *obj = yyjson_mut_obj(doc); \
        if (!obj || !save_field(doc, obj, "$type", 5, yyjson_mut_uint(doc, v->tag))) return NULL; \
        yyjson_mut_val *payload; \
        switch (v->tag) { Cases(SAVE_ENCODE_CASE) default: return NULL; } \
        return save_field(doc, obj, "$value", 6, payload) ? obj : NULL; \
    }

#define FIELDS_ItemBase(F) \
    F(I32, ItemId) F(Text, ItemName) F(I32, Rarity) F(I64, ObtainedAt) F(Bool, IsLocked)
#define FIELDS_WeaponItem(F) \
    FIELDS_ItemBase(F) F(F32, AttackPower) F(F32, CritRate) F(I32, Durability) F(I32, Slot) \
    F(Text, GemSocketA) F(Text, GemSocketB)
SAVE_OBJECT(WeaponItem, FIELDS_WeaponItem)
#define FIELDS_ArmorItem(F) \
    FIELDS_ItemBase(F) F(F32, Defense) F(F32, MagicResist) F(I32, Durability) F(I32, Slot) \
    F(I32, SetId)
SAVE_OBJECT(ArmorItem, FIELDS_ArmorItem)
#define FIELDS_ConsumableItem(F) \
    FIELDS_ItemBase(F) F(I32, Count) F(I32, MaxStack) F(F32, HealAmount) F(F32, ManaAmount) \
    F(Text, Effect)
SAVE_OBJECT(ConsumableItem, FIELDS_ConsumableItem)
#define FIELDS_MountItem(F) \
    FIELDS_ItemBase(F) F(F32, SpeedBonus) F(Bool, CanFly) F(Text, MountSkin) F(I32, StaminaPool)
SAVE_OBJECT(MountItem, FIELDS_MountItem)
#define FIELDS_QuestItem(F) \
    FIELDS_ItemBase(F) F(I32, QuestId) F(Text, ObjectiveName) F(Bool, IsKeyItem) \
    F(I32, RequiredCount)
SAVE_OBJECT(QuestItem, FIELDS_QuestItem)
#define FIELDS_PetItem(F) \
    FIELDS_ItemBase(F) F(Text, PetName) F(I32, Loyalty) F(F32, ExpMultiplier) F(I32, PetLevel) \
    F(Bool, IsAwakened)
SAVE_OBJECT(PetItem, FIELDS_PetItem)
#define FIELDS_RelicItem(F) \
    FIELDS_ItemBase(F) F(I32, SetId) F(F32, PowerLevel) F(I32, SocketCount) F(Text, MainStat) \
    F(Text, SubStatA) F(Text, SubStatB)
SAVE_OBJECT(RelicItem, FIELDS_RelicItem)
#define CASES_Item(F) \
    F(WeaponItem, 3211252899u) F(ArmorItem, 1223328520u) F(ConsumableItem, 3365980012u) \
    F(MountItem, 2141326566u) F(QuestItem, 3174259297u) F(PetItem, 1523240130u) \
    F(RelicItem, 1501496156u)
SAVE_UNION(Item, CASES_Item)
SAVE_ARRAY(Items, Item)

#define FIELDS_SkillBase(F) \
    F(I32, SkillId) F(Text, SkillName) F(I32, Level) F(I32, Tier) F(Bool, IsUnlocked)
#define FIELDS_ActiveSkill(F) \
    FIELDS_SkillBase(F) F(F32, CastTime) F(F32, Cooldown) F(I32, ManaCost) F(Text, TargetType) \
    F(F32, BaseDamage)
SAVE_OBJECT(ActiveSkill, FIELDS_ActiveSkill)
#define FIELDS_PassiveSkill(F) \
    FIELDS_SkillBase(F) F(F32, TriggerChance) F(Text, TriggerCondition) F(F32, StatBonus) \
    F(Text, AffectedStat)
SAVE_OBJECT(PassiveSkill, FIELDS_PassiveSkill)
#define FIELDS_UltimateSkill(F) \
    FIELDS_SkillBase(F) F(F32, ChargeRate) F(I32, ChargeMax) F(F32, UltimateDamage) \
    F(I32, ActiveDuration) F(Bool, HasTransformation)
SAVE_OBJECT(UltimateSkill, FIELDS_UltimateSkill)
#define FIELDS_SupportSkill(F) \
    FIELDS_SkillBase(F) F(F32, HealPower) F(F32, ShieldAmount) F(I32, BuffDuration) \
    F(Text, AppliedBuff)
SAVE_OBJECT(SupportSkill, FIELDS_SupportSkill)
#define CASES_Skill(F) \
    F(ActiveSkill, 3917674515u) F(PassiveSkill, 78228142u) F(UltimateSkill, 3954045156u) \
    F(SupportSkill, 962937140u)
SAVE_UNION(Skill, CASES_Skill)
SAVE_ARRAY(Skills, Skill)

#define FIELDS_EventLogBase(F) \
    F(I64, Timestamp) F(I32, Category) F(Text, Summary)
#define FIELDS_CombatEventLog(F) \
    FIELDS_EventLogBase(F) F(I32, TargetId) F(I32, DamageDealt) F(Bool, IsCritical) \
    F(Text, SkillUsed) F(Bool, IsKillingBlow)
SAVE_OBJECT(CombatEventLog, FIELDS_CombatEventLog)
#define FIELDS_CraftingEventLog(F) \
    FIELDS_EventLogBase(F) F(I32, RecipeId) F(Text, ItemName) F(Bool, Success) \
    F(I32, MaterialsUsed)
SAVE_OBJECT(CraftingEventLog, FIELDS_CraftingEventLog)
#define FIELDS_TradeEventLog(F) \
    FIELDS_EventLogBase(F) F(I32, PartnerId) F(I64, GoldAmount) F(Integers, ItemIds) \
    F(Bool, IsPlayerInitiated)
SAVE_OBJECT(TradeEventLog, FIELDS_TradeEventLog)
#define FIELDS_AchievementEventLog(F) \
    FIELDS_EventLogBase(F) F(I32, AchievementId) F(Text, AchievementName) F(I32, RewardGold) \
    F(I32, RewardDiamond)
SAVE_OBJECT(AchievementEventLog, FIELDS_AchievementEventLog)
#define CASES_Event(F) \
    F(CombatEventLog, 1608896306u) F(CraftingEventLog, 2513064104u) F(TradeEventLog, 1203559192u) \
    F(AchievementEventLog, 1227394609u)
SAVE_UNION(Event, CASES_Event)
SAVE_ARRAY(Events, Event)

#define FIELDS_ActiveBuff(F) \
    F(I32, Type) F(F32, Value) F(I32, RemainSeconds) F(Text, Source) F(Bool, IsDebuff)
SAVE_OBJECT(ActiveBuff, FIELDS_ActiveBuff)
SAVE_ARRAY(Buffs, ActiveBuff)
#define FIELDS_CharacterStats(F) \
    F(I32, Hp) F(I32, MaxHp) F(I32, Mp) F(I32, MaxMp) F(F32, Attack) F(F32, Defense) \
    F(F32, Speed) F(F32, CritRate) F(F32, CritDamage) F(I32, Level)
SAVE_OBJECT(CharacterStats, FIELDS_CharacterStats)
#define FIELDS_GuildInfo(F) \
    F(I32, GuildId) F(Text, GuildName) F(Text, GuildTag) F(I32, GuildLevel) F(I64, GuildExp) \
    F(I32, MemberCount) F(I32, MaxMemberCount) F(Text, GuildNotice) F(Bool, IsPublic) \
    F(I64, CreatedAt)
SAVE_OBJECT(GuildInfo, FIELDS_GuildInfo)
#define FIELDS_StatsEnvelope(F) \
    F(I64, Timestamp) F(Text, Tag) F(I32, Version) F(CharacterStats, Payload)
SAVE_OBJECT(StatsEnvelope, FIELDS_StatsEnvelope)
#define FIELDS_GuildEnvelope(F) \
    F(I64, Timestamp) F(Text, Tag) F(I32, Version) F(GuildInfo, Payload)
SAVE_OBJECT(GuildEnvelope, FIELDS_GuildEnvelope)
#define FIELDS_CharacterSaveData(F) \
    F(I32, CharacterId) F(Text, CharacterName) F(I32, Class) F(I32, ServerRegion) \
    F(I64, TotalPlayTime) F(I64, LastSaveAt) F(Bool, IsOnline) F(Bool, IsDeleted) \
    F(I32, VipLevel) F(I64, DiamondCount) F(I64, CoinCount) F(I32, PvpRating) F(I32, PveRating) \
    F(Text, HomeRegion) F(Text, Title) F(CharacterStats, Stats) F(GuildInfo, Guild) \
    F(StatsEnvelope, StatsSnapshot) F(GuildEnvelope, GuildSnapshot) F(Items, Bag) \
    F(Items, Storage) F(Skills, Skills) F(Events, RecentEvents) F(Buffs, ActiveBuffs) \
    F(Levels, SkillLevels) F(Records, Records) F(Titles, UnlockedTitles)
SAVE_OBJECT(CharacterSaveData, FIELDS_CharacterSaveData)

typedef struct {
    save_CharacterSaveData model;
    save_arena arena;
    size_t values;
} save_context;

static uint64_t save_read_batch(save_context *ctx, char *input, size_t size, yyjson_alc *pool, int count) {
    uint64_t consumed = 0;
    for (int i = 0; i < count; ++i) {
        yyjson_doc *doc = yyjson_read_opts(input, size, 0, pool, NULL);
        if (!doc) return 0;
        ctx->arena.used = 0;
        bool ok = read_CharacterSaveData(&ctx->arena, yyjson_doc_get_root(doc), &ctx->model);
        consumed += yyjson_doc_get_read_size(doc);
        yyjson_doc_free(doc);
        if (!ok) return 0;
    }
    return consumed;
}

static uint64_t save_write_batch(const save_context *ctx, char *output, size_t capacity, yyjson_alc *pool, int count) {
    uint64_t written = 0;
    for (int i = 0; i < count; ++i) {
        yyjson_mut_doc *doc = yyjson_mut_doc_new(pool);
        if (!doc) return 0;
        /* Reuse the pool but rebuild every key, value and container on every write. */
        if (!yyjson_mut_doc_set_val_pool_size(doc, ctx->values)) {
            yyjson_mut_doc_free(doc);
            return 0;
        }
        yyjson_mut_val *root = write_CharacterSaveData(doc, &ctx->model);
        yyjson_mut_doc_set_root(doc, root);
        size_t bytes = root ? yyjson_mut_write_buf(output, capacity, doc, 0, NULL) : 0;
        yyjson_mut_doc_free(doc);
        if (!bytes) return 0;
        written += bytes;
    }
    return written;
}
#endif
