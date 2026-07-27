from PySide6.QtCore import QLocale

from curvealign.config.product import UiLanguage
from curvealign.ui.i18n import EN, UiStrings, resolve_ui_language
from curvealign.ui.i18n_zh import ZH


def test_translation_catalogs_have_identical_keys() -> None:
    assert EN.keys() == ZH.keys()


def test_system_language_uses_chinese_only_for_a_chinese_locale() -> None:
    assert (
        resolve_ui_language(
            UiLanguage.SYSTEM,
            QLocale(QLocale.Language.Chinese, QLocale.Country.China),
        )
        is UiLanguage.ZH_CN
    )
    assert (
        resolve_ui_language(
            UiLanguage.SYSTEM,
            QLocale(QLocale.Language.English, QLocale.Country.UnitedStates),
        )
        is UiLanguage.EN
    )
    assert (
        resolve_ui_language(
            UiLanguage.SYSTEM,
            QLocale(QLocale.Language.Japanese, QLocale.Country.Japan),
        )
        is UiLanguage.EN
    )


def test_explicit_language_overrides_system_locale() -> None:
    chinese_locale = QLocale(QLocale.Language.Chinese, QLocale.Country.China)
    assert resolve_ui_language(UiLanguage.EN, chinese_locale) is UiLanguage.EN
    assert UiStrings(UiLanguage.EN).text("start") == "Start"
    assert UiStrings(UiLanguage.ZH_CN).text("start") == "开始计算"
