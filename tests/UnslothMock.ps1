$listener = [Net.HttpListener]::new()
$listener.Prefixes.Add('http://127.0.0.1:18888/')
$listener.Start()
Write-Host 'Mock ready on localhost:18888'
for ($i = 0; $i -lt 3; $i++) {
    $context = $listener.GetContext()
    $reader = [IO.StreamReader]::new($context.Request.InputStream)
    $body = $reader.ReadToEnd()
    $reader.Dispose()
    $obj = $body | ConvertFrom-Json
    $last = $obj.messages[-1]
    $types = @($last.content | ForEach-Object { $_.type }) -join ','
    $hasImage = $body.Contains('data:image/jpeg;base64,')
    Write-Host "Path=$($context.Request.Url.AbsolutePath) Model=$($obj.model) Turns=$($obj.messages.Count) Types=$types Image=$hasImage Auth=$([bool]$context.Request.Headers['Authorization'])"
    $json = '{"choices":[{"message":{"role":"assistant","content":"Mock reply"}}]}'
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $context.Response.ContentType = 'application/json'
    $context.Response.ContentLength64 = $bytes.Length
    $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
    $context.Response.Close()
}
$listener.Stop()