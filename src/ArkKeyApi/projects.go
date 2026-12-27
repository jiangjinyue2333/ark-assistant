package main

import (
	"encoding/json"
	"errors"

	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
)

func projectListRequest(body map[string]interface{}) (universal.RequestUniversal, error) {
	offset, ok := body["Offset"].(json.Number)
	number, err := offset.Int64()
	if len(body) != 2 || !ok || err != nil || number < 0 || number >= 10000 || number%100 != 0 || body["Limit"] != json.Number("100") {
		return universal.RequestUniversal{}, errors.New("invalid project list request")
	}
	return universal.RequestUniversal{ServiceName: "iam", Action: "ListProjects",
		Version: "2021-08-01", HttpMethod: universal.GET, ContentType: universal.Default}, nil
}
