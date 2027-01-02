package main

import (
	"encoding/json"
	"errors"
	"time"

	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
)

func billListRequest(body map[string]interface{}) (universal.RequestUniversal, error) {
	invalid := errors.New("invalid bill list request")
	month, ok := body["BillPeriod"].(string)
	if _, err := time.Parse("2006-01", month); !ok || err != nil {
		return universal.RequestUniversal{}, invalid
	}
	offset, ok := body["Offset"].(json.Number)
	n, err := offset.Int64()
	if len(body) != 5 || !ok || err != nil || n < 0 || n > 2147483597 || n%50 != 0 ||
		body["Limit"] != json.Number("50") || body["NeedRecordNum"] != json.Number("1") {
		return universal.RequestUniversal{}, invalid
	}
	owners, ok := body["OwnerID"].([]interface{})
	if !ok || len(owners) != 1 {
		return universal.RequestUniversal{}, invalid
	}
	owner, ok := owners[0].(json.Number)
	id, err := owner.Int64()
	if !ok || err != nil || id <= 0 {
		return universal.RequestUniversal{}, invalid
	}
	return universal.RequestUniversal{ServiceName: "billing", Action: "ListBill", Version: "2022-01-01",
		HttpMethod: universal.POST, ContentType: universal.ApplicationJSON}, nil
}
