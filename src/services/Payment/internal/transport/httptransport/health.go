package httptransport

import (
	"context"
	"net/http"
	"time"

	"github.com/bytedance/gopkg/util/logger"
	"github.com/gin-gonic/gin"
)

func RegisterHealthRoutes(router *gin.Engine, ping func(ctx context.Context) error) {
	healthGroup := router.Group("/health")
	healthGroup.GET("/live", liveHandler)
	healthGroup.GET("/ready", func(c *gin.Context) {
		readyHandler(c, ping)
	})
}

func liveHandler(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"status": "ok",
	})
}

func readyHandler(c *gin.Context, ping func(ctx context.Context) error) {
	ctx, cancel := context.WithTimeout(c.Request.Context(), 5*time.Second)
	defer cancel()

	if err := ping(ctx); err != nil {
		logger.Error("Failed to ping database", "error", err)
		c.JSON(http.StatusServiceUnavailable, gin.H{
			"status": "not ok",
		})
		return
	}

	c.JSON(http.StatusOK, gin.H{
		"status": "ready",
	})
}
