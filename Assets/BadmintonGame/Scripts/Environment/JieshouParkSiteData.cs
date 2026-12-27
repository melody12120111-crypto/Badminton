using System;

namespace BadmintonGame.Environment
{
    public enum CourtVisualBlendMode
    {
        IntegratedOutdoorPad = 0, // Crisp outdoor acrylic court + grounded skirt seamlessly blending with Google 3D Tiles
        LinesAndNetOnly = 1       // Crisp BWF court lines + net directly overlaid onto Google 3D Tiles ground surface
    }

    /// <summary>
    /// Reference geographic data and double-precision WGS84 geodesic utilities for
    /// 桃園市桃園區介壽公園 (Jieshou Park, Taoyuan District, Taoyuan City, Taiwan).
    /// NOTE: Exact per-court sub-meter center/heading depends on which outdoor court in the park
    /// the user targets; always preserve existing CesiumGeoreference placement and refine via
    /// the double-precision Jieshou Park Alignment Tool.
    /// </summary>
    public static class JieshouParkSiteData
    {
        public const string VenueNameZh = "桃園市桃園區介壽公園";
        public const string VenueShortNameZh = "桃園介壽公園戶外羽球場";
        public const string VenueAddressZh = "桃園市桃園區南豐街419巷（介壽路／介新街口）";

        // OpenStreetMap park centroid reference (way 170181215)
        public const double ParkReferenceLatitude = 24.9792200;
        public const double ParkReferenceLongitude = 121.3054200;

        // Initial WGS84 ellipsoidal height fallback for Taoyuan District plateau (~100m MSL + ~18m geoid undulation)
        public const double DefaultEllipsoidalHeightMeters = 118.0;

        // Official CWA weather stations for Taoyuan District / Taoyuan City
        public const string TaoyuanDistrictCwaStationId = "C0C480"; // 桃園測站（桃園區自動氣象站）
        public const string TaoyuanDistrictCwaStationName = "桃園測站（桃園區）";
        public const string TaoyuanSynopticCwaStationId = "467050"; // 新屋氣象站（桃園市署屬有人站，支援 C-B0024-001）
        public const string TaoyuanSynopticCwaStationName = "新屋氣象站（桃園市）";

        public const long GooglePhotorealistic3DTilesAssetId = 2275207;

        /// <summary>
        /// Checks whether a CesiumGeoreference coordinate is still at Cesium's factory Colorado default
        /// (or 0,0) rather than already positioned near Taoyuan / Taiwan.
        /// </summary>
        public static bool IsNearTaoyuanJieshouPark(double latitude, double longitude)
        {
            return Math.Abs(latitude - ParkReferenceLatitude) < 0.05 &&
                   Math.Abs(longitude - ParkReferenceLongitude) < 0.05;
        }

        /// <summary>
        /// Moves a WGS84 (lat, lon) coordinate by meter offsets defined in the badminton court's local XZ frame
        /// (+Z = courtForwardAzimuthDeg clockwise from true North, +X = 90 deg to the right of +Z).
        /// Uses double-precision WGS84 curvature approximations accurate to sub-millimeter over park distances.
        /// </summary>
        public static void OffsetLatLonByCourtMeters(
            double baseLatitudeDeg,
            double baseLongitudeDeg,
            double courtForwardAzimuthDeg,
            double deltaCourtRightMeters,
            double deltaCourtForwardMeters,
            out double newLatitudeDeg,
            out double newLongitudeDeg)
        {
            double azRad = courtForwardAzimuthDeg * (Math.PI / 180.0);
            double sinA = Math.Sin(azRad);
            double cosA = Math.Cos(azRad);

            // +Z (forward) points along (East = sinA, North = cosA)
            // +X (right)   points along (East = cosA, North = -sinA)
            double deltaEastMeters = deltaCourtForwardMeters * sinA + deltaCourtRightMeters * cosA;
            double deltaNorthMeters = deltaCourtForwardMeters * cosA - deltaCourtRightMeters * sinA;

            double latRad = baseLatitudeDeg * (Math.PI / 180.0);
            double metersPerDegLat = 111132.92 - 559.82 * Math.Cos(2.0 * latRad) + 1.175 * Math.Cos(4.0 * latRad);
            double metersPerDegLon = 111412.84 * Math.Cos(latRad) - 93.5 * Math.Cos(3.0 * latRad);

            newLatitudeDeg = baseLatitudeDeg + (deltaNorthMeters / metersPerDegLat);
            newLongitudeDeg = baseLongitudeDeg + (deltaEastMeters / Math.Max(1.0, metersPerDegLon));
        }
    }
}
