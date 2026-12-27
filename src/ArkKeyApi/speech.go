package main

import (
	"encoding/json"
	"errors"
	"regexp"
	"unicode/utf8"

	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
)

func speechAction(action string) bool {
	return action == "ServiceStatus" || action == "ActivateService" || action == "ListAPIKeys" || action == "CreateAPIKey" || action == "UpdateAPIKey" || action == "DeleteAPIKey"
}

func speechRequest(action string, body map[string]interface{}) (universal.RequestUniversal, error) {
	project, ok := body["ProjectName"].(string)
	valid := ok && regexp.MustCompile(`^[A-Za-z0-9_-]{1,64}$`).MatchString(project)
	switch action {
	case "ServiceStatus", "ActivateService":
		valid = valid && len(body) == 2 && body["ResourceID"] == "volc.service_type.10074"
	case "ListAPIKeys":
		page, pageOK := body["PageNumber"].(json.Number)
		number, err := page.Int64()
		valid = valid && len(body) == 3 && pageOK && err == nil && number >= 1 && number <= 100 && body["PageSize"] == json.Number("100")
	case "CreateAPIKey":
		name, nameOK := body["Name"].(string)
		valid = valid && len(body) == 2 && nameOK && utf8.RuneCountInString(name) >= 1 && utf8.RuneCountInString(name) <= 64 && regexp.MustCompile(`^[\p{L}\p{N}_.-]+$`).MatchString(name)
	case "UpdateAPIKey", "DeleteAPIKey":
		id, idOK := body["ID"].(json.Number)
		number, err := id.Int64()
		valid = valid && idOK && err == nil && number > 0 && number <= 2147483647
		fields := 2
		if action == "UpdateAPIKey" {
			if value, exists := body["Name"]; exists {
				name, nameOK := value.(string)
				valid = valid && nameOK && utf8.RuneCountInString(name) >= 1 && utf8.RuneCountInString(name) <= 64 && regexp.MustCompile(`^[\p{L}\p{N}_.-]+$`).MatchString(name)
				fields++
			}
			if value, exists := body["Disable"]; exists {
				_, boolOK := value.(bool)
				valid = valid && boolOK
				fields++
			}
			valid = valid && fields > 2
		}
		valid = valid && len(body) == fields
	default:
		valid = false
	}
	if !valid {
		return universal.RequestUniversal{}, errors.New("invalid speech request")
	}
	return universal.RequestUniversal{ServiceName: "speech_saas_prod", Action: action,
		Version: "2025-05-20", HttpMethod: universal.POST, ContentType: universal.ApplicationJSON}, nil
}
