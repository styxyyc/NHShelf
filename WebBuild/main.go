// The same CSS and JS bundles are embedded in both phone hosts.
package main

import (
	"os"

	"github.com/evanw/esbuild/pkg/api"
)

func main() {
	result := api.Build(api.BuildOptions{
		EntryPoints: []string{"../App/Mobile/Web/main.js", "../App/Mobile/Web/main.css"},
		Outdir:      "../.build/mobile", Bundle: true, Write: true,
		Format: api.FormatESModule, Platform: api.PlatformBrowser,
		LogLevel: api.LogLevelWarning, Charset: api.CharsetUTF8,
		Target:           api.ES2020,
		Engines:          []api.Engine{{Name: api.EngineIOS, Version: "15"}},
		MinifyWhitespace: true, MinifyIdentifiers: true, MinifySyntax: true,
		LegalComments: api.LegalCommentsInline,
	})
	if len(result.Errors) > 0 {
		os.Exit(1)
	}
}
