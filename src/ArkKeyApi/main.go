package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"os"
	"regexp"
	"time"

	"github.com/volcengine/volcengine-go-sdk/service/sts"
	"github.com/volcengine/volcengine-go-sdk/volcengine"
	"github.com/volcengine/volcengine-go-sdk/volcengine/credentials"
	"github.com/volcengine/volcengine-go-sdk/volcengine/custom"
	"github.com/volcengine/volcengine-go-sdk/volcengine/defaults"
	"github.com/volcengine/volcengine-go-sdk/volcengine/session"
	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
	"github.com/volcengine/volcengine-go-sdk/volcengine/volcengineerr"
)

func transportClient() *http.Client {
	return &http.Client{Timeout: 40 * time.Second,
		CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
}

func apiConfig(creds *credentials.Credentials) *volcengine.Config {
	return volcengine.NewConfig().WithCredentials(creds).WithRegion("cn-beijing").
		WithEndpoint("open.volcengineapi.com").WithDisableSSL(false).WithMaxRetries(0).WithHTTPClient(transportClient()).
		WithForceJsonNumberDecode(func(context.Context, custom.RequestInfo) bool { return true })
}

func invoke(args []string) (interface{}, error) {
	if len(args) != 3 || len(args[1]) == 0 || len(args[1]) > 100 {
		return nil, errors.New("invalid arguments")
	}
	action := args[0]
	switch action {
	case "GetCallerIdentity", "ListApiKeys", "GetRawApiKey", "CreateApiKey", "DeleteApiKey", "UpdateApiKey", "ListProjects", "ListBill":
	default:
		if !rechargeAction(action) && !speechAction(action) && !safeModeAction(action) {
			return nil, errors.New("unsupported action")
		}
	}
	var body map[string]interface{}
	decoder := json.NewDecoder(bytes.NewBufferString(args[2]))
	decoder.UseNumber()
	if err := decoder.Decode(&body); err != nil || body == nil {
		return nil, errors.New("invalid JSON")
	}
	if decoder.Decode(new(interface{})) != io.EOF {
		return nil, errors.New("extra JSON")
	}
	request := universal.RequestUniversal{ServiceName: "ark", Action: action,
		Version: "2024-01-01", HttpMethod: universal.POST, ContentType: universal.ApplicationJSON}
	if action == "ListBill" {
		var err error
		request, err = billListRequest(body)
		if err != nil {
			return nil, err
		}
	}
	if safeModeAction(action) {
		var err error
		request, err = safeModeRequest(action, body)
		if err != nil {
			return nil, err
		}
	}
	if action == "ListProjects" {
		var err error
		request, err = projectListRequest(body)
		if err != nil {
			return nil, err
		}
	}
	if speechAction(action) {
		var err error
		request, err = speechRequest(action, body)
		if err != nil {
			return nil, err
		}
	}
	// Validate financial requests before even loading credentials.
	if rechargeAction(action) {
		if _, err := rechargeRequest(volcengine.NewConfig(), action, body); err != nil {
			return nil, err
		}
	}
	credentials, selected, err := defaults.NewCliOrDefaultCredentials(defaults.CliOrDefaultOptions{Profile: args[1], Persist: true})
	if err != nil {
		return nil, errors.New("login required")
	}
	if selected == nil || selected.DefaultChain || selected.ProfileName != args[1] {
		return nil, errors.New("profile mismatch")
	}
	cfg := apiConfig(credentials)
	if action == "ListBill" {
		cfg.WithRegion("cn-north-1")
	}
	if rechargeAction(action) {
		request, err = rechargeRequest(cfg, action, body)
		if err != nil {
			return nil, err
		}
	}
	sess, err := session.NewSession(cfg)
	if err != nil {
		return nil, errors.New("session failed")
	}
	if action == "GetCallerIdentity" {
		result, err := sts.New(sess).GetCallerIdentityWithContext(context.Background(), &sts.GetCallerIdentityInput{})
		if err != nil {
			return nil, err
		}
		return map[string]interface{}{"ResponseMetadata": map[string]interface{}{"Action": action}, "Result": result}, nil
	}
	return universal.New(sess).DoCall(request, &body)
}

func main() {
	output := os.Stdout
	quiet, err := os.OpenFile(os.DevNull, os.O_WRONLY, 0)
	if err != nil {
		os.Exit(1)
	}
	defer quiet.Close()
	os.Stdout, os.Stderr = quiet, quiet
	result, err := invoke(os.Args[1:])
	if err != nil {
		// Never forward SDK diagnostics: they can contain request headers or secret values.
		code := "KeyManagementFailed"
		if len(os.Args) > 1 && os.Args[1] == "ListBill" {
			code = "BillingQueryFailed"
		}
		if len(os.Args) > 1 && rechargeAction(os.Args[1]) {
			code = "RechargeFailed"
		}
		if len(os.Args) > 1 && speechAction(os.Args[1]) {
			code = "SpeechServiceFailed"
		}
		if err.Error() == "login required" {
			code = "KeyManagementLoginRequired"
		}
		var sdkError volcengineerr.Error
		if errors.As(err, &sdkError) && regexp.MustCompile(`^[A-Za-z][A-Za-z0-9._]{0,95}$`).MatchString(sdkError.Code()) {
			code = sdkError.Code()
		}
		_ = json.NewEncoder(output).Encode(map[string]interface{}{"ok": false, "error": map[string]string{
			"code": code, "message": "Official API request failed; verify authorization and query state before retrying."}})
		os.Exit(1)
	}
	if json.NewEncoder(output).Encode(result) != nil {
		os.Exit(1)
	}
}
