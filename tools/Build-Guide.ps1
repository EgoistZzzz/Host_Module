param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs/QUICKSTART.md'
$body = (ConvertFrom-Markdown -LiteralPath $source).Html.Replace('src="images/', 'src="docs/images/').Replace('href="TIMER_CNT-TimeAxis.md"', 'href="docs/TIMER_CNT-TimeAxis.md"')
$body = $body.Replace('href="SDK.md"', 'href="docs/SDK.md"').Replace('href="DEVELOPMENT.md"', 'href="docs/DEVELOPMENT.md"')
$body = $body -replace '<h3 id="[^"]+">([^<]+)</h3>', { '<h3 id="' + ($_.Groups[1].Value.ToLowerInvariant() -replace ' ', '-') + '">' + $_.Groups[1].Value + '</h3>' }
$body = $body -replace '<h4 id="[^"]+">联合录波</h4>', '<h4 id="联合录波">联合录波</h4>'
$html = @"
<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>MotorHost · 使用说明</title>
<style>
body{max-width:960px;margin:auto;padding:2vw 4vw 6em;font:17px/1.75 "Microsoft YaHei",sans-serif;color:#18304b}
h1,h2,a{color:#1657bf}h2{padding-top:1em;border-top:1px solid #d6e3f3}
img{max-width:100%;border:1px solid #cddcef}table{border-collapse:collapse}
th,td{border:1px solid #cddcef;padding:.45em .8em;text-align:left}
li{margin:.55em 0}code,th,pre{background:#edf4ff}pre{padding:1em;overflow:auto}
@media print{h2,h3{break-after:avoid}table,img{break-inside:avoid}}
</style><main>$body</main></html>
"@
[IO.File]::WriteAllText($OutputPath,$html)
