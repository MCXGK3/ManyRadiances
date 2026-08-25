using Modding.Menu;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ManyRadiances.Runtime
{
    internal static class MenuPresentation
    {
        internal static void AttachMarquee(
            MenuScreen screen,
            string optionName,
            Func<string> valueProvider,
            RuntimeLog log,
            float width = 470f)
        {
            MenuOptionHorizontal option = screen?.GetComponentsInChildren<MenuOptionHorizontal>(true)
                .FirstOrDefault(item => string.Equals(item.gameObject.name, optionName, StringComparison.Ordinal));
            if (option == null)
            {
                log?.WarnLimited("menu.marquee.missing." + optionName,
                    $"Could not attach long-text scrolling to menu option '{optionName}'");
                return;
            }
            MenuValueMarquee marquee = option.gameObject.GetComponent<MenuValueMarquee>() ??
                                        option.gameObject.AddComponent<MenuValueMarquee>();
            marquee.Configure(option, valueProvider, width);
        }

        internal static void AttachDirtyWarning(
            MenuScreen screen,
            SwitchCoordinator switcher,
            RuntimeLog log,
            string message)
        {
            if (screen == null || switcher == null) return;
            GameObject warning = new GameObject(
                "ManyRadiance Dirty Warning", typeof(RectTransform), typeof(CanvasRenderer));
            warning.transform.SetParent(screen.transform, false);
            RectTransform rect = warning.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1450f, 55f);
            rect.anchoredPosition = new Vector2(0f, -365f);

            Text text = warning.AddComponent<Text>();
            text.font = MenuResources.TrajanBold;
            text.fontSize = 34;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = new Color(1f, 0.38f, 0.2f, 1f);
            text.text = message;
            Outline outline = warning.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
            outline.effectDistance = new Vector2(2f, -2f);

            DirtyWarningPresenter presenter = warning.AddComponent<DirtyWarningPresenter>();
            presenter.Configure(text, switcher, log);
        }
    }

    internal sealed class MenuValueMarquee : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private readonly TextGenerator _generator = new TextGenerator();
        private MenuOptionHorizontal _option;
        private Func<string> _provider;
        private float _width;
        private string _fullText = string.Empty;
        private bool _hovered;
        private bool _wasFocused;
        private int _offset;
        private float _nextRefresh;
        private float _nextStep;

        internal void Configure(MenuOptionHorizontal option, Func<string> provider, float width)
        {
            _option = option;
            _provider = provider;
            _width = Math.Max(240f, width);
            RefreshValue(force: true);
        }

        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;

        private void Update()
        {
            if (_option == null || _option.optionText == null) return;
            float now = Time.unscaledTime;
            if (now >= _nextRefresh)
            {
                _nextRefresh = now + 0.2f;
                RefreshValue(force: false);
            }

            bool focused = _hovered || EventSystem.current?.currentSelectedGameObject == gameObject;
            if (focused != _wasFocused)
            {
                _wasFocused = focused;
                _offset = 0;
                _nextStep = now + 0.9f;
                Render();
            }
            if (!focused || Fits(_fullText) || now < _nextStep) return;
            _offset = (_offset + 1) % Math.Max(1, _fullText.Length + 5);
            _nextStep = now + 0.14f;
            Render();
        }

        private void LateUpdate()
        {
            if (_option == null || _option.optionText == null || _wasFocused) return;
            string resting = RestingText();
            if (!string.Equals(_option.optionText.text, resting, StringComparison.Ordinal))
                _option.optionText.text = resting;
            if (_option.optionList?.Length > 0 &&
                !string.Equals(_option.optionList[0], resting, StringComparison.Ordinal))
                _option.optionList[0] = resting;
        }

        private void RefreshValue(bool force)
        {
            string value;
            try { value = _provider?.Invoke() ?? "—"; }
            catch (Exception) { value = "—"; }
            if (!force && string.Equals(value, _fullText, StringComparison.Ordinal)) return;
            _fullText = value;
            _offset = 0;
            if (_option?.optionList?.Length > 0) _option.optionList[0] = RestingText();
            Render();
        }

        private void Render()
        {
            Text text = _option?.optionText;
            if (text == null) return;
            if (Fits(_fullText))
            {
                text.text = _fullText;
                return;
            }
            text.text = _wasFocused ? Window(_fullText, _offset) : Prefix(_fullText);
        }

        private string RestingText() => Fits(_fullText) ? _fullText : Prefix(_fullText);

        private string Prefix(string value)
        {
            string result = string.Empty;
            foreach (char character in value)
            {
                string candidate = result + character + "…";
                if (!Fits(candidate)) break;
                result += character;
            }
            return result + "…";
        }

        private string Window(string value, int offset)
        {
            string loop = value + "     ";
            string result = string.Empty;
            for (int index = 0; index < loop.Length; index++)
            {
                char character = loop[(offset + index) % loop.Length];
                string candidate = result + character;
                if (result.Length > 0 && !Fits(candidate)) break;
                result = candidate;
            }
            return result;
        }

        private bool Fits(string value)
        {
            Text text = _option?.optionText;
            if (text == null || string.IsNullOrEmpty(value)) return true;
            TextGenerationSettings settings = text.GetGenerationSettings(new Vector2(10000f, 80f));
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            float preferred = _generator.GetPreferredWidth(value, settings) / text.pixelsPerUnit;
            return preferred <= _width;
        }
    }

    internal sealed class DirtyWarningPresenter : MonoBehaviour
    {
        private Text _text;
        private SwitchCoordinator _switcher;
        private RuntimeLog _log;
        private bool _lastVisible;

        internal void Configure(Text text, SwitchCoordinator switcher, RuntimeLog log)
        {
            _text = text;
            _switcher = switcher;
            _log = log;
            Refresh();
        }

        private void Update() => Refresh();

        private void Refresh()
        {
            bool visible = _switcher?.IsDirty == true;
            if (_text != null) _text.enabled = visible;
            if (visible && !_lastVisible)
                _log?.InfoOnce("menu.dirty-warning", "Displayed the root-menu Dirty restart warning");
            _lastVisible = visible;
        }
    }
}
