package main

import (
	"errors"

	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
)

func safeModeAction(action string) bool {
	return action == "GetAutoSetFreeLimit" || action == "OpenAutoSetFreeLimit" || action == "CloseAutoSetFreeLimit"
}

func safeModeRequest(action string, body map[string]interface{}) (universal.RequestUniversal, error) {
	valid := (action == "GetAutoSetFreeLimit" || action == "OpenAutoSetFreeLimit") && len(body) == 0
	if action == "CloseAutoSetFreeLimit" {
		valid = len(body) == 1 && body["StopAllModelTokenLimit"] == true
	}
	if !valid {
		return universal.RequestUniversal{}, errors.New("invalid safe mode request")
	}
	return universal.RequestUniversal{ServiceName: "ark", Action: action, Version: "2024-01-01",
		HttpMethod: universal.POST, ContentType: universal.ApplicationJSON}, nil
}
