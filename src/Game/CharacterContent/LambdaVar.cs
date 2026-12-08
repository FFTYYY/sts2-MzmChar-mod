using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
// AbstractModel for hook out modifiers parameter

namespace MzmChar.Game;

/// <summary>
/// 通用 calculated DynamicVar：每次卡牌 UpdateCardPreview 时调一次 lambda 算出当前值。
/// 用于"抽牌数 = 本回合以 X 形态打出的牌数"这类需要实时算的 N。
///
/// 有 ModifierKind 选项决定是否再用 Hook.ModifyDamage / Hook.ModifyBlock 处理一次：
///   - None  : PreviewValue = lambda 返回值。loc 显示 base 值
///   - Damage: PreviewValue = Hook.ModifyDamage(lambda 值)（应用 Strength / Vulnerable / etc.）
///   - Block : PreviewValue = Hook.ModifyBlock(lambda 值)（应用 Dex / Frail / etc.）
///
/// loc 里 plain "{Name}" 和 ":diff()" 都显示 PreviewValue（v0.113 起 DynamicVar.ToString 返回 (int)PreviewValue）。
///
/// **只写 PreviewValue / EnchantedValue，绝不写 BaseValue**（gotchas #77）：
///   UpdateCardPreview 只在本机刷新卡面时调，两台机器调用时机不同；而 BaseValue 参与原版洗牌前的排序
///   （CardModel.CompareTo 逐个比 DynamicVar 的 BaseValue），写了它 = 联机洗牌两边顺序不同 → State divergence。
///   原版注释也写明 BaseValue 才是改游戏状态时用的值，PreviewValue 只用于显示。
///
/// 用法：
///   new LambdaVar("MoTotalDmg", card => MuCards * Per, ModifierKind.Damage)
///   OnPlay **不要**读这个 var（它的值是显示用的、依赖本机刷新时机），按同样的公式在 OnPlay 里现算。
/// </summary>
public class LambdaVar : DynamicVar
{
    public enum ModifierKind { None, Damage, Block }

    private readonly Func<CardModel, decimal>? _calc;
    private readonly Func<CardModel, Creature?, decimal>? _calcWithTarget;
    private readonly ModifierKind _kind;

    public LambdaVar(string name, Func<CardModel, decimal> calc, ModifierKind kind = ModifierKind.None)
        : base(name, 0)
    {
        _calc = calc;
        _kind = kind;
    }

    /// <summary>
    /// Target-aware overload: lambda 拿到当前 hover 的 target（Imitate 这种"基于敌人意图"算的卡用）。
    /// `card.CurrentTarget` 在 hover 预览时不一定及时——直接拿 UpdateCardPreview 的 target 参数最可靠。
    /// </summary>
    public LambdaVar(string name, Func<CardModel, Creature?, decimal> calc, ModifierKind kind = ModifierKind.None)
        : base(name, 0)
    {
        _calcWithTarget = calc;
        _kind = kind;
    }

    public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
    {
        var raw = _calcWithTarget != null ? _calcWithTarget(card, target) : _calc!(card);

        // 只动显示用的两个值；BaseValue 保持构造时的值（两台机器一致），见类注释
        if (_kind == ModifierKind.None || card.Owner == null || card.CombatState == null)
        {
            EnchantedValue = raw;
            PreviewValue = raw;
            return;
        }

        var creature = card.Owner.Creature;
        if (creature == null) { EnchantedValue = raw; PreviewValue = raw; return; }

        // EnchantedValue = raw (modifier 应用之前)，PreviewValue = modified
        // ToHighlightedString (IL-verified) 用 PreviewValue.CompareTo(EnchantedValue) 决定绿/红染色
        // —— 必须在 :diff() formatter 下才生效（plain `{Var}` 走 ToString→BaseValue 不染色）
        decimal modified;
        if (_kind == ModifierKind.Damage)
        {
            var dealer = creature;
            var dmgTarget = target ?? creature;
            // v0.108 加了 CardPlay 参数；display preview 无 CardPlay context，传 null
            // （vanilla DamageVar.UpdateCardPreview 也这么做，IL-verified，见 report_57 §4.3）
            modified = Sts2Compat.ModifyDamageCompat(
                card.Owner.RunState!, card.CombatState, dmgTarget, dealer,
                raw, ValueProp.Move, card, null,
                ModifyDamageHookType.All, previewMode, out _);
        }
        else // Block
        {
            modified = Hook.ModifyBlock(
                card.CombatState, creature, raw, ValueProp.Move, card, null, out _);
        }
        EnchantedValue = raw;
        PreviewValue = modified;
    }
}
