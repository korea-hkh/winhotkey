using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public enum ValidationOutcome
{
    Ok,
    Unchanged,
    Blocked,
    Warning,
    Duplicate,
}

public sealed record ValidationResult(
    ValidationOutcome Outcome,
    string? Reason = null,
    Guid? ConflictItemId = null,
    string? ConflictItemName = null)
{
    public static readonly ValidationResult Valid = new(ValidationOutcome.Ok);
    public static readonly ValidationResult Same = new(ValidationOutcome.Unchanged);
}

public static class HotkeyValidator
{
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const int VkF1 = 0x70;
    private const int VkF4 = 0x73;
    private const int VkF12 = 0x7B;

    private static readonly HashSet<int> BlockedCtrlKeys =
    [
        'C', 'V', 'X', 'Z', 'Y', 'A', 'S', 'F', 'P', 'W', 'T', VkEscape,
    ];

    private static readonly HashSet<int> BlockedAltKeys =
    [
        VkF4, VkTab, VkEscape, VkSpace,
    ];

    private static readonly HashSet<int> WarningCtrlShiftKeys =
    [
        'T', 'N', VkEscape,
    ];

    public static ValidationResult Validate(
        KeyCombination candidate,
        IEnumerable<HotkeyItemModel> items,
        Guid editingId)
    {
        HotkeyItemModel? editingItem = null;
        foreach (var item in items)
        {
            if (item.Id == editingId)
            {
                editingItem = item;
                break;
            }
        }

        // 1. 같은 항목의 현재 키와 동일 -> 변화 없음
        var currentCombo = editingItem?.ToKeyCombination();
        if (currentCombo is not null && currentCombo.Equals(candidate))
            return ValidationResult.Same;

        var mods = candidate.Modifiers;
        var vk = candidate.VirtualKey;

        // 2. 비허용/무효 가상 키 차단 (마우스 좌/우클릭·Win 키·범위 외 VK — JSON 가져오기 우회 차단)
        if (vk <= 0 || vk > 0xFE ||
            vk is KeyCombination.VkLButton or KeyCombination.VkRButton
                or VkLWin or VkRWin)
        {
            return new ValidationResult(
                ValidationOutcome.Blocked,
                Strings.Get("Validation.InvalidKeyBlocked"));
        }

        // 3. (v1.3) 마우스 버튼(휠 클릭·뒤로·앞으로) 분기 — 수식 키 필수, 통과 시 내부 중복만 검사
        if (KeyCombination.IsMouseButtonVk(vk))
        {
            if (mods == HotkeyModifier.None)
            {
                return new ValidationResult(
                    ValidationOutcome.Blocked,
                    Strings.Get("Validation.MouseModifierRequired"));
            }

            var mouseDuplicate = FindDuplicate(candidate, items, editingId);
            return mouseDuplicate ?? ValidationResult.Valid;
        }

        var isFunctionKey = vk is >= VkF1 and <= VkF12;

        // 4. 수식 키 없음 + (F1~F12 아님) -> 차단
        if (mods == HotkeyModifier.None && !isFunctionKey)
        {
            return new ValidationResult(
                ValidationOutcome.Blocked,
                Strings.Get("Validation.NeedModifier"));
        }

        // 5. Shift 단독 + 문자·숫자·기호·Space·Enter -> 차단
        if (mods == HotkeyModifier.Shift && IsShiftBlockedKey(vk))
        {
            return new ValidationResult(
                ValidationOutcome.Blocked,
                Strings.Get("Validation.ShiftOnlyBlocked"));
        }

        // 6. 핵심 편집·시스템 차단 목록 일치 -> 차단
        if (mods == HotkeyModifier.Control && BlockedCtrlKeys.Contains(vk))
        {
            return new ValidationResult(
                ValidationOutcome.Blocked,
                Strings.Get("Validation.CoreEditBlocked"));
        }

        if (mods == HotkeyModifier.Alt && BlockedAltKeys.Contains(vk))
        {
            return new ValidationResult(
                ValidationOutcome.Blocked,
                Strings.Get("Validation.CoreSystemBlocked"));
        }

        // 7. 다른 항목(활성·비활성 무관)과 중복 -> Duplicate
        var duplicate = FindDuplicate(candidate, items, editingId);
        if (duplicate is not null)
            return duplicate;

        // 8. 경고 목록 일치 -> Warning
        if (mods == HotkeyModifier.None && isFunctionKey)
        {
            return new ValidationResult(
                ValidationOutcome.Warning,
                Strings.Get("Validation.WarnFunctionKey"));
        }

        if (mods == HotkeyModifier.Shift && isFunctionKey)
        {
            return new ValidationResult(
                ValidationOutcome.Warning,
                Strings.Get("Validation.WarnShiftFunctionKey"));
        }

        if (mods == (HotkeyModifier.Control | HotkeyModifier.Shift) &&
            (WarningCtrlShiftKeys.Contains(vk) || vk is >= '0' and <= '9'))
        {
            return new ValidationResult(
                ValidationOutcome.Warning,
                Strings.Get("Validation.WarnCommonApp"));
        }

        if (mods == HotkeyModifier.Alt && vk is >= '0' and <= '9')
        {
            return new ValidationResult(
                ValidationOutcome.Warning,
                Strings.Get("Validation.WarnCommonApp"));
        }

        // 7. 통과
        return ValidationResult.Valid;
    }

    private static ValidationResult? FindDuplicate(
        KeyCombination candidate,
        IEnumerable<HotkeyItemModel> items,
        Guid editingId)
    {
        foreach (var item in items)
        {
            if (item.Id == editingId) continue;
            var existing = item.ToKeyCombination();
            if (existing is not null && existing.Equals(candidate))
            {
                return new ValidationResult(
                    ValidationOutcome.Duplicate,
                    Strings.Format("Validation.Duplicate", item.Name),
                    item.Id,
                    item.Name);
            }
        }

        return null;
    }

    private static bool IsShiftBlockedKey(int vk) =>
        vk is (>= '0' and <= '9')
            or (>= 'A' and <= 'Z')
            or (>= 0xBA and <= 0xDF)
            or 0xE2
            or VkSpace
            or VkReturn;
}
