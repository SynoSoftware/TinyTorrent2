# Fails when a tooltip or a message is too wide for its place, in any shipped
# language. It measures the catalogues' texts, so it needs no build.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

# A tooltip is at most this wide, as docs/contracts/ui.md rules, and TipText
# puts this gap between a fact's label and its value.
$widest = 400
$factGap = 16

# A notification draws each sentence of its message on one line, 414 pixels wide
# at a font size of 14: the toast's 480, less its edge and padding and the
# 32-pixel icon with its gap. Measure-Line measures at 12.
$widestSentence = 354

$languages = 'en', 'es', 'fr', 'nl', 'pt', 'zh'
$texts = @{}
foreach ($language in $languages) {
    $texts[$language] =
        Get-Content (Join-Path $PSScriptRoot "../src/Resources/$language.json") -Raw | ConvertFrom-Json -AsHashtable
}

$face = [Windows.Media.Typeface]::new(
    [Windows.Media.FontFamily]::new('Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI'),
    [Windows.FontStyles]::Normal, [Windows.FontWeights]::Normal, [Windows.FontStretches]::Normal)

function Measure-Line([string] $Text) {
    [Windows.Media.FormattedText]::new(
        $Text, [cultureinfo]::InvariantCulture, 'LeftToRight', $face, 12,
        [Windows.Media.Brushes]::Black, 1.0).WidthIncludingTrailingWhitespace
}

function Measure-Tip([string] $Text) {
    $label = $value = $line = 0
    foreach ($part in $Text -split "`n") {
        $fact = $part -split "`t", 2
        if ($fact.Count -eq 2) {
            $label = [Math]::Max($label, (Measure-Line $fact[0]))
            $value = [Math]::Max($value, (Measure-Line $fact[1]))
        }
        else {
            $line = [Math]::Max($line, (Measure-Line $part))
        }
    }
    [Math]::Max($line, $label -gt 0 ? $label + $factGap + $value : 0)
}

# A tooltip's key ends in _tip, and only a tooltip lists facts, so a tab marks
# one. A tooltip under another key is not measured.
$tips = foreach ($group in $texts.en.Keys) {
    foreach ($key in $texts.en[$group].Keys) {
        if ($key -match '_tip(_|$)' -or $texts.en[$group][$key].Contains("`t")) { "$group.$key" }
    }
}

# What a notification can show, apart from its title.
$messages = @($texts.en.errors.Keys | ForEach-Object { "errors.$_" }) +
    @($texts.en.work.Keys -match '^download_|_result$' | ForEach-Object { "work.$_" }) +
    @($texts.en.about.Keys -match '^update_(?!.*_tip$)' | ForEach-Object { "about.$_" }) +
    @($texts.en.subtitles.Keys -match '^failure_' | ForEach-Object { "subtitles.$_" }) +
    'notifications.search_limit_files_one', 'notifications.search_limit_files_other'
# Headline.Lines breaks a message at the same places.
$sentences = [regex] '(?<=[.!?])\s+(?=[\p{Lu}¿¡])|(?<=[。！？])\s*(?=.)|\n'

$failures = foreach ($language in $languages) {
    foreach ($message in $messages) {
        $group, $key = $message -split '\.'
        foreach ($sentence in $sentences.Split($texts[$language][$group][$key])) {
            $width = Measure-Line $sentence
            if ($width -gt $widestSentence) {
                "$language $message is $([Math]::Round($width)) wide: $sentence"
            }
        }
    }
    foreach ($tip in $tips) {
        $group, $key = $tip -split '\.'
        $text = $texts[$language][$group][$key]
        if (!$text) { continue }
        $width = Measure-Tip $text
        if ($width -gt $widest) { "$language $tip is $([Math]::Round($width)) wide: $text" }
    }
}
if ($failures) {
    $failures
    throw "$(@($failures).Count) texts to rewrite."
}
"$(@($tips).Count) tooltips and $($messages.Count) messages checked in $($languages.Count) languages."
