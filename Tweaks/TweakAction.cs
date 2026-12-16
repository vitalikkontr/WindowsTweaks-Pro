using System;

namespace WindowsTweaks
{
    internal sealed class TweakAction
    {
        public string Description { get; }
        public Action Apply { get; }
        public Action Revert { get; }

        /// <summary>
        /// Одноразовое действие (сброс DNS, сброс сети и т.п.): выполняется по кнопке «Применить»,
        /// но не запоминается как «применённый» твик — его можно запускать повторно.
        /// </summary>
        public bool IsOneShot { get; }

        /// <summary>
        /// Необязательная ручная проверка «твик действительно действует в системе».
        /// Если не задана, состояние определяется автоматически «пробным прогоном» Apply
        /// (запись в реестр и смена типа запуска служб сравниваются с текущими значениями).
        /// Нужна для твиков, которые меняют систему командами (powercfg, bcdedit, DISM...).
        /// </summary>
        public Func<bool> IsActive { get; }

        public TweakAction(string description, Action apply, Action revert, bool isOneShot = false, Func<bool> isActive = null)
        {
            Description = description;
            Apply = apply;
            Revert = revert;
            IsOneShot = isOneShot;
            IsActive = isActive;
        }
    }
}
