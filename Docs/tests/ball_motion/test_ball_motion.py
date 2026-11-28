import math
import unittest

from Docs.Design.BallMotion.ball_motion import (
    BallSimulator, MotionConfig, Plane, drive_speed_fraction, forward_speed_mps,
    lateral_speed_ratio, radius_from_growth, reverse_speed_ratio,
)


class BallMotionTests(unittest.TestCase):
    def test_fast_sweep_does_not_tunnel_thin_wall(self):
        # 100 m diameter: the WLK cap is 146.7 m/s, so -100 m/s is kept and one
        # 0.1 s step moves 10 m, well past the 50 m radius clearance of x = 60.
        self.assertGreater(forward_speed_mps(100.0), 100.0)
        sim = BallSimulator(MotionConfig(fixed_dt_s=0.1, base_radius_m=50.0, max_radius_m=50.0,
                                         friction_per_s=0, braking_mps2=0,
                                         rolling_resistance_mps2=0, lateral_grip_per_s=0))
        sim.state.x = 60.0
        sim.state.y = 50.0
        sim.state.vx = -100.0
        wall = Plane(1, 0, 0, offset_m=0)
        sim.advance(0.1, walls=(wall,))
        self.assertGreaterEqual(sim.state.x, 50.0-1e-9)
        self.assertGreaterEqual(sim.state.vx, -1e-9)

    def test_slopes_5_to_15_degrees_stay_supported_and_stable(self):
        for slope in (5, 10, 15):
            sim = BallSimulator()
            for _ in range(240):
                sim.advance(1/120, forward=0.6, slope_deg=slope)
            expected_floor = math.tan(math.radians(slope))*sim.state.x
            self.assertGreaterEqual(sim.state.y+1e-9, expected_floor+sim.state.radius_m)
            self.assertEqual(sim.state.vy, 0.0)
            self.assertEqual(sim.state.stuck_seconds, 0.0)
            self.assertTrue(math.isfinite(sim.state.y))

    def test_delay_and_fixed_step_are_bounded_and_reproducible(self):
        a, b = BallSimulator(), BallSimulator()
        for _ in range(100):
            a.advance(0.025, forward=1, turn=.2)
        b.advance(2.5, forward=1, turn=.2)
        self.assertLess(abs(a.state.x-b.state.x), 1e-9)
        self.assertLess(abs(a.state.z-b.state.z), 1e-9)
        self.assertLess(a._accumulator, a.config.fixed_dt_s+1e-9)

    def test_growth_clamps_and_parameters_remain_legal_at_max(self):
        self.assertEqual(radius_from_growth(.5, 2, 2), 2)
        sim = BallSimulator()
        sim.set_growth(1)
        sim.advance(1/120, forward=1, turn=1)
        self.assertEqual(sim.state.radius_m, sim.config.max_radius_m)

    def test_out_of_bounds_recovers_to_origin(self):
        sim = BallSimulator(MotionConfig(bounds_half_extent_m=1))
        sim.state.x = 2
        sim.advance(sim.config.fixed_dt_s)
        self.assertTrue(sim.state.out_of_bounds)
        self.assertEqual((sim.state.x, sim.state.z), (0.0, 0.0))

    # ---- WLK speed table (mirror of Runtime/Motion/WlkRunParamMath.cs) ----

    def test_forward_speed_table_matches_the_csharp_reference_values(self):
        # 222 mm: SpeedF = trunc(33 + (97-33)*(22/300)) = 37.
        for diameter, mps in ((0.3, 1.5), (1.0, 160/36), (3.0, 340/36), (12.0, 957/36),
                              (0.05, 0.25), (0.222, 37/36)):
            with self.subTest(diameter=diameter):
                self.assertAlmostEqual(forward_speed_mps(diameter), mps, places=9)
        self.assertAlmostEqual(forward_speed_mps(0.0), 9/36)
        self.assertAlmostEqual(forward_speed_mps(5000.0), 40280/36)
        self.assertAlmostEqual(reverse_speed_ratio(1.0), 67/160)
        self.assertAlmostEqual(lateral_speed_ratio(1.0), 67/160)

    # ---- Inertia model (WLK A2 defaults; Docs/Design/BallMotor/BALL_INERTIA.md) ----

    @staticmethod
    def _run(sim, seconds, **inputs):
        speeds = []
        for _ in range(int(round(seconds/sim.config.fixed_dt_s))):
            sim.advance(sim.config.fixed_dt_s, **inputs)
            speeds.append(math.hypot(sim.state.vx, sim.state.vz))
        return speeds

    def test_forward_terminal_speed_is_the_cap_and_ramp_is_monotone(self):
        sim = BallSimulator()
        speeds = self._run(sim, 8.0, forward=1)
        cap = forward_speed_mps(2*sim.state.radius_m)
        self.assertAlmostEqual(cap, 160/36)  # 1 m ball
        self.assertAlmostEqual(speeds[-1], cap, places=6)
        self.assertTrue(all(b >= a-1e-12 for a, b in zip(speeds, speeds[1:])))
        self.assertLessEqual(max(speeds), cap+1e-9)

    def test_forward_intent_uses_the_wlk_stick_thresholds(self):
        for power, fraction in ((0.145, 0.2), (0.29, 0.4), (0.5, 0.4),
                                (0.989, 0.4), (0.99, 1.0), (1.0, 1.0), (-0.5, 0.4)):
            with self.subTest(power=power):
                self.assertAlmostEqual(drive_speed_fraction(power), fraction)
                sim = BallSimulator()
                self._run(sim, 3.0, forward=power)
                cap = forward_speed_mps(1.0)
                if power < 0:
                    cap *= reverse_speed_ratio(1.0)
                self.assertAlmostEqual(sim.state.vz, math.copysign(cap*fraction, power))
        self.assertEqual(drive_speed_fraction(0.0), 0.0)

    def test_reducing_push_rolls_down_to_target_without_a_jump(self):
        cap = forward_speed_mps(1.0)
        s = cap / MotionConfig().max_speed_mps
        for sign, initial in ((1, cap), (-1, cap*reverse_speed_ratio(1.0))):
            target = 0.4 * initial
            sim = BallSimulator(MotionConfig(fixed_dt_s=0.02))
            self._run(sim, 1.2, forward=sign)
            self.assertAlmostEqual(sign * sim.state.vz, initial)
            for i, speed in enumerate(self._run(sim, 1.4, forward=sign*0.5), 1):
                self.assertAlmostEqual(speed, max(target, initial - i*0.038*s))

    def test_half_reverse_brakes_before_using_the_reverse_target(self):
        sim = BallSimulator(MotionConfig(fixed_dt_s=0.02))
        sim.state.vz = 4.0
        s = forward_speed_mps(1.0) / sim.config.max_speed_mps
        for i, speed in enumerate(self._run(sim, 0.8, forward=-0.5), 1):
            self.assertAlmostEqual(speed, 4.0 - i*0.08*s)
        self._run(sim, 1.2, forward=-0.5)
        self.assertAlmostEqual(sim.state.vz, -0.4*forward_speed_mps(1.0)*reverse_speed_ratio(1.0))

    def test_release_coasts_monotonically_to_rest_without_reversing(self):
        sim = BallSimulator()
        self._run(sim, 8.0, forward=1)
        speeds = []
        for _ in range(int(4/sim.config.fixed_dt_s)):
            sim.advance(sim.config.fixed_dt_s)
            speeds.append(sim.state.vz)
        self.assertTrue(all(b <= a+1e-12 for a, b in zip(speeds, speeds[1:])))
        self.assertGreaterEqual(min(speeds), 0.0)
        self.assertEqual(speeds[-1], 0.0)
        s = forward_speed_mps(1.0) / sim.config.max_speed_mps
        self.assertAlmostEqual(speeds[0], forward_speed_mps(1.0) - 1.9*s*sim.config.fixed_dt_s)
        # A visible glide, not an instant stop: still moving 0.5 s after release.
        self.assertGreater(speeds[int(0.5/sim.config.fixed_dt_s)], 1.0)

    def test_reverse_input_brakes_faster_than_coasting(self):
        coast, brake = BallSimulator(), BallSimulator()
        for sim in (coast, brake):
            self._run(sim, 8.0, forward=1)
        self._run(coast, 0.5)
        self._run(brake, 0.5, forward=-1)
        self.assertLess(brake.state.vz, coast.state.vz)

    def test_reverse_speed_is_capped_at_speed_b_over_speed_f(self):
        sim = BallSimulator()
        speeds = self._run(sim, 12.0, forward=-1)
        cap = forward_speed_mps(1.0) * reverse_speed_ratio(1.0)
        self.assertAlmostEqual(cap, 67/36)
        self.assertAlmostEqual(sim.state.vz, -cap, places=6)
        self.assertLessEqual(max(speeds), cap+1e-9)

    def test_turn_lags_velocity_direction_behind_heading_and_grip_orders_it(self):
        lags = []
        for grip in (1.2, 2.0, 3.0):
            sim = BallSimulator(MotionConfig(lateral_grip_per_s=grip))
            self._run(sim, 8.0, forward=1)
            while sim.state.heading_deg < 90.0:
                sim.advance(sim.config.fixed_dt_s, forward=1, turn=1)
            vel_deg = math.degrees(math.atan2(sim.state.vx, sim.state.vz)) % 360.0
            lags.append(sim.state.heading_deg - vel_deg)
        self.assertTrue(all(l > 5.0 for l in lags))
        self.assertTrue(lags[0] > lags[1] > lags[2])

    # Diameters (m) of a 30 cm ball, a 1 m ball and a 5 m ball.
    DIAMETERS = (0.3, 1.0, 5.0)

    def _sized(self, diameter, dt=0.02):
        cfg = MotionConfig(fixed_dt_s=dt, base_radius_m=0.15, max_radius_m=1000.0)
        sim = BallSimulator(cfg)
        sim.state.radius_m = diameter / 2.0
        return sim

    def test_start_up_time_is_the_same_at_every_size(self):
        results = []
        for diameter in self.DIAMETERS:
            sim = self._sized(diameter)
            cap = forward_speed_mps(diameter)
            times = {}
            t = 0.0
            while 0.95 not in times and t < 10:
                sim.advance(0.02, forward=1)
                t += 0.02
                v = sim.state.vz
                for q in (0.5, 0.95):
                    if q not in times and v >= q*cap - 1e-9:
                        times[q] = t
            results.append((times[0.5], times[0.95]))
        for r in results:
            self.assertAlmostEqual(r[0], results[0][0], places=6)
            self.assertAlmostEqual(r[1], results[0][1], places=6)
        # 地图 0：7.5 m/s² × s，0.02 s 步进，起步时间与参考球相同。
        self.assertAlmostEqual(results[0][1], 0.52, delta=0.05)

    def test_release_glide_in_metres_scales_with_the_speed_multiplier(self):
        glides = []
        for diameter in self.DIAMETERS:
            sim = self._sized(diameter)
            s = forward_speed_mps(diameter) / sim.config.max_speed_mps
            self._run(sim, 6.0, forward=1)
            z0 = sim.state.z
            while math.hypot(sim.state.vx, sim.state.vz) > 0.1*s:
                sim.advance(0.02)
            glides.append((sim.state.z - z0) / s)
        for g in glides:
            self.assertAlmostEqual(g, glides[0], places=6)
        # 参考球（s = 1，4 m/s）滑行 4.17 m；其它球径 × s。
        self.assertAlmostEqual(glides[0], 4.17, delta=0.01)

    def test_terminal_speed_follows_the_table_and_turn_rate_does_not_scale(self):
        small, big = self._sized(0.3), self._sized(5.0)
        for sim in (small, big):
            self._run(sim, 20.0, forward=1)
        self.assertAlmostEqual(small.state.vz, 1.5, places=6)
        self.assertAlmostEqual(big.state.vz, 463/36, places=6)
        a, b = self._sized(0.3), self._sized(5.0)
        a.advance(0.02, turn=1)
        b.advance(0.02, turn=1)
        self.assertAlmostEqual(a.state.heading_deg, b.state.heading_deg, places=9)

    def test_legacy_equivalent_values_stop_in_about_half_a_second(self):
        # Old-behaviour comparison set: braking = rolling resistance = 8, huge grip.
        legacy = MotionConfig(acceleration_mps2=5.0, braking_mps2=8.0, friction_per_s=1.2,
                              rolling_resistance_mps2=8.0, lateral_grip_per_s=1000.0)
        sim = BallSimulator(legacy)
        self._run(sim, 8.0, forward=1)
        coast = self._run(sim, 1.0)
        self.assertEqual(coast[int(0.5/legacy.fixed_dt_s)+5], 0.0)


if __name__ == "__main__":
    unittest.main()
