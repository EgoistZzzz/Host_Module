param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs/QUICKSTART.md'
$body = (ConvertFrom-Markdown -LiteralPath $source).Html.Replace('src="images/', 'src="docs/images/').Replace('href="TIMER_CNT-TimeAxis.md"', 'href="docs/TIMER_CNT-TimeAxis.md"')
$body = $body -replace '<h3 id="[^"]+">(自定义串口输出|波特率校正|时间轴校正|保存与回放|驱动和运行环境|自动查找串口|按钮和控件速查|开发环境)</h3>', '<h3 id="$1">$1</h3>'
$body = $body -replace '<h3 id="[^"]+">CAN 参数怎么填</h3>', '<h3 id="can-参数怎么填">CAN 参数怎么填</h3>'
$html = @"
<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>MotorHost · 使用说明</title>
<style>
body{max-width:960px;margin:auto;padding:2vw 4vw 6em;font:17px/1.75 "Microsoft YaHei",sans-serif;color:#18304b}
h1,h2,a{color:#1657bf}h2{padding-top:1em;border-top:1px solid #d6e3f3}
img{width:100%;border:1px solid #cddcef}table{border-collapse:collapse}
th,td{border:1px solid #cddcef;padding:.45em .8em;text-align:left}
li{margin:.55em 0}code,th,pre{background:#edf4ff}pre{padding:1em;overflow:auto}
@media print{h2,h3{break-after:avoid}table,img{break-inside:avoid}}
</style><main>$body</main></html>
"@
[IO.File]::WriteAllText($OutputPath,$html)
