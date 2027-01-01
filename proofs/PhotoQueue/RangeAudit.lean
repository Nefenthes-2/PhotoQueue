import PhotoQueue.RankChange

/- The signs of the three exponential boost differences are derived in docs/example.md. -/
namespace RangeAudit
open Lean.Grind RankChange

def arrivals : List Int := [0,0,100,1100,2000,2000,2100,3100,4000,4000,4100,5100,5220,5260]
def work : List Int := [1100,1500,160,128,1100,1500,220,176,1100,1180,120,80,80,80]

def total (i j k : Bool) : Int := (fullTrace i j k).sum + work.sum - arrivals.sum

theorem data_sums : arrivals.sum = 38080 ∧ work.sum = 8524 := by decide

theorem objective (i j k : Bool) :
    total i j k = 11908 + (if i then 0 else 32) + (if j then 0 else 44) +
      (if k then 40 else 0) := by
  unfold total
  rw [full_cost,data_sums.1,data_sums.2]
  omega

variable {T : Type} [LT T] [DecidableLT T]

-- Три разности сдвигов Range, известны только их стороны от общего возраста.
theorem range_case {d g₁ g₂ g₃ : T}
    (a : d < g₁) (b : d < g₂) (c : ¬d < g₃) :
    total (decide (d<g₁)) (decide (d<g₂)) (decide (d<g₃)) = 11908 := by
  rw [decide_eq_true a,decide_eq_true b,decide_eq_false c]
  decide

variable [IntModule T]
-- Нижняя граница в единицах суммы задержек, для произвольной общей отсечки.
theorem step_bound [LE T] [Std.IsLinearOrder T] [Std.LawfulOrderLT T] [OrderedAdd T]
    [Min T] [Max T] [Std.LawfulOrderMin T] [Std.LawfulOrderMax T] [DecidableLE T]
    (active : Bool) (h : Nat) {d g₁ g₂ g₃ B : T}
    (nn : 0 ≤ B) (lo : g₁ ≤ g₃) (hi : g₂ ≤ g₃) :
    11940 ≤ total (vote active 160 128 h d g₁ B)
                  (vote active 220 176 h d g₂ B)
                  (vote active 120 80 h d g₃ B) := by
  have e := all_scales (age:=d) active h nn lo hi
  have ref : (fullTrace true true false).sum = 41464 := by decide
  rw [ref] at e
  unfold total
  rw [data_sums.1,data_sums.2]
  omega

-- Достижимость, включая h = 180, h = 190 и левый конец 176.
-- Из предпосылок следует, что вне второй пары нет достаточного преимущества.
theorem step_tight (h : Nat) (left : 176 ≤ h) (right : h < 220)
    {d g₁ g₂ g₃ B : T} (a : ¬d < g₁ + 0) (b : d < g₂ + B) (c : ¬d < g₃ + 0) :
    total (vote true 160 128 h d g₁ B) (vote true 220 176 h d g₂ B)
          (vote true 120 80 h d g₃ B) = 11940 := by
  have no1 : ¬ (128 ≤ h ∧ h < 160) := by omega
  have no3 : ¬ (80 ≤ h ∧ h < 120) := by omega
  have yes : 176 ≤ h ∧ h < 220 := ⟨left,right⟩
  simp only [vote, jump, ite_eq_right no1, ite_eq_left yes, ite_eq_right no3, true_and, a, b, c,
    decide_true, decide_false]
  decide

theorem step250 {d g₁ g₂ g₃ B : T}
    (a : ¬d < g₁ + 0) (b : ¬d < g₂ + 0) (c : ¬d < g₃ + 0) :
    total (vote true 160 128 250 d g₁ B) (vote true 220 176 250 d g₂ B)
          (vote true 120 80 250 d g₃ B) = 11984 := by
  have no1 : ¬ (128 ≤ 250 ∧ 250 < (160:Nat)) := by decide
  have no2 : ¬ (176 ≤ 250 ∧ 250 < (220:Nat)) := by decide
  have no3 : ¬ (80 ≤ 250 ∧ 250 < (120:Nat)) := by decide
  simp only [vote, jump, ite_eq_right no1, ite_eq_right no2, ite_eq_right no3, true_and, a, b, c,
    decide_false]
  decide

end RangeAudit
