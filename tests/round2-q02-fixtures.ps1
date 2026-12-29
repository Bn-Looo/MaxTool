# Only local synthetic markup, no network, rendering, system settings or installer execution.
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'tools\AuditQualityGate.ps1')
$pkg='MaxTool-0.69-Setup-1228-2002.exe'; $sha='a'*64; $other='b'*64
$btn="<a class='btn primary' href='$pkg'>Download</a>";$hash="<b>$sha</b>"
$count=0
function Case([string]$Label,[bool]$Want,[string]$Html,[int]$Status=200,[string]$Digest=$sha) {
    $actual=Test-OnlineReleaseHtml $Html $Status $pkg $Digest
    if ($actual -ne $Want) { throw "$Label expected=$Want actual=$actual" }
    Write-Output "PASS $Label"; $script:count++
}
Case 'flat-good' $true "$btn$hash"
Case 'quoted-case-names' $true "<SECTION><A CLASS=""download btn"" HREF=""./$pkg"">go</A><code>$sha</code></SECTION>"
Case 'one-release-block' $true "<main><section id='release'><div>$btn</div><div><code>$sha</code></div></section></main>"
Case 'site-primary-mirror-identity' $true "<section id='top'><a data-main-download class='btn' href='$pkg'>go</a></section><section id='release'><a class='btn' href='#top'>mirror</a><p>$pkg</p>$hash</section>"
Case 'unrelated-secondary-links-ok' $true "<article>$btn<a class='btn secondary' href='#help'>Help</a>$hash</article>"
Case 'gt-in-real-quoted-attribute' $true "<div><a title='2 > 1' class='btn' href='$pkg'>Download</a>$hash</div>"
Case 'whitespace-entities-in-owned-attributes' $true "<a class='btn&#x20;good' href='./$pkg'>Go</a>$hash"
Case 'data-href-is-not-href' $false "<a class='btn' data-href='$pkg' href='old.exe'>Go</a>$hash"
Case 'data-class-is-not-class' $false "<a data-class='btn' href='$pkg'>Go</a>$hash"
Case 'template-anchor' $false "<template>$btn</template>$hash"
Case 'template-sha' $false "$btn<template>$sha</template>"
Case 'title-not-visible' $false "$btn<title>$sha</title>"
Case 'attribute-sha' $false "$btn<i data-sha='$sha'></i>"
Case 'comment-sha' $false "$btn<!-- $sha -->"
Case 'script-inert' $false "<script>z = ""$btn"";</script>$hash"
Case 'style-inert' $false "$btn<style>.n{content:'$sha'}</style>"
Case 'noscript-inert' $false "$btn<noscript>$sha</noscript>"
Case 'ancestor-hidden' $false "<div hidden>$btn</div>$hash"
Case 'hidden-sha-ancestor' $false "$btn<div aria-hidden='TRUE'>$hash</div>"
Case 'hidden-style' $false "<article><div style='display: none !important;'>$btn</div>$hash</article>"
Case 'inert-anchor' $false "<section inert>$btn</section>$hash"
Case 'nonexact-class' $false "<a href='$pkg' class='btn-next'>go</a>$hash"
Case 'misleading-quoted-other-attribute' $false "<a other=""href='$pkg' class='btn'"" href='old.exe'>Go</a>$hash"
Case 'duplicate-href-rejected' $false "<a class='btn' href='old.exe' href='$pkg'>Go</a>$hash"
Case 'base-does-not-redirect-relative-link' $false "<html><head><base href='https://invalid.example/'></head><body>$btn$hash</body></html>"
Case 'other-section-sha' $false "<section>$btn</section><section>$hash</section>"
Case 'unrelated-div-sha' $false "<div>$btn</div><div>$hash</div>"
Case 'stale-printed-filename' $false "<section><a data-main-download class='btn' href='$pkg'>go</a></section><section id='release'>old.exe $hash</section>"
Case 'conflicting-main-button' $false "<article>$btn<a data-main-download class='btn' href='old.exe'>primary</a>$hash</article>"
Case 'divergent-install-links' $false "<article>$btn<a class='btn' href='old.exe'>other</a>$hash</article>"
Case 'conflicting-digests' $false "<article>$btn $sha $other</article>"
Case 'http-non-200' $false "$btn$hash" 404
Case 'wrong-digest-length' $false "$btn$hash" 200 ('a'*63)
Case 'longer-hex-cannot-contain-digest' $false "$btn<b>0$sha</b>"
Case 'disabled-download' $false "<a href='$pkg' class='btn' aria-disabled='true'>no</a>$hash"
Case 'other-origin' $false "<a href='https://invalid.example/$pkg' class='btn'>go</a>$hash"
Case 'sibling-metadata-only' $false "<section id='release'>$btn</section><footer data-sha='$sha'></footer>"
Case 'off-block-hash' $false "<section id='release'>$btn</section><section>$pkg $hash</section>"
Case 'css-class-hidden-block' $false "<style>.archived{display:none!important}</style><section class='archived'>$btn$hash</section>"
Case 'trailing-css-hides-hash' $false "<section id='release'>$btn<div class='secret'>$hash</div></section><style>#release > .secret { visibility: hidden; }</style>"
Case 'unrelated-css-ancestor' $true "<style>#other > .secret {display:none}</style><section id='release'>$btn<div class='secret'>$hash</div></section>"
Case 'template-css-does-not-hide-release' $true "<template><style>.ok{display:none}</style></template><section class='ok'>$btn$hash</section>"
Write-Output ("Q02 fixtures total={0} shell={1} edition={2}" -f $count,$PSVersionTable.PSVersion,$PSVersionTable.PSEdition)
