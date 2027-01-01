/-
Ограничение возраста старейшего снимка.
Memory работает в целых миллисекундах. Protection использует линейно
упорядоченную аддитивную группу без округления и деления.
Ключевые теоремы — take_oldest, rectangle, last_only, safe_repeated,
missed_once, delay_count, delay_sum, rank_count и batch_example.
Lean 4.36.0, только Init. Единица времени произвольна.
-/
import Init
namespace Memory
def threshold (T m cap : Nat) := max T (min (cap*T) (m-T))

theorem reserve {T m w cap : Nat} (old : T ≤ w) (defer : w < threshold T m cap) :
    w+T < m ∧ w < cap*T := by unfold threshold at defer; omega

theorem no_bypass {T m w : Nat} (old : 2*T ≤ w) :
    threshold T m 2 ≤ w ∧ 2*T ≤ w := by unfold threshold; omega

def protect (T m w cap : Nat) (active : Bool) : Bool :=
  (active || decide (threshold T m cap ≤ w)) && decide (2*T ≤ w)

theorem take_oldest {T m w : Nat} (old : 2*T ≤ w) (active : Bool) :
    protect T m w 2 active = true := by
  have act := (no_bypass (m:=m) old).1
  simp [protect,act,old]

theorem after_gap {T m w cap d : Nat} (old : T ≤ w) (defer : w < threshold T m cap)
    (bound : d ≤ T) : w+d < m := by have := reserve old defer; omega

theorem high_window {T m w : Nat} (old : 2*T ≤ w) (defer : w < threshold T m 4) :
    3*T < m ∧ w < 4*T := by unfold threshold at defer; omega

theorem bad : threshold 3000 10000 4 = 7000 ∧ protect 3000 10000 6200 4 false = false ∧
   protect 3000 10000 6200 2 false = true := by decide

end Memory

open Lean.Grind
namespace Protection
variable {T : Type} [IntModule T] [LE T] [LT T] [Std.IsLinearOrder T]
  [Std.LawfulOrderLT T] [OrderedAdd T] [Min T] [Max T] [Std.LawfulOrderMin T] [Std.LawfulOrderMax T]
set_option linter.unusedSectionVars false
set_option linter.unusedVariables false

theorem high (a b : T) : a ≤ max a b ∧ b ≤ max a b :=
  (Std.LawfulOrderSup.max_le_iff _ _ _).mp (Std.le_refl _)
theorem low (a b : T) : min a b ≤ a ∧ min a b ≤ b :=
  (Std.LawfulOrderInf.le_min_iff _ _ _).mp (Std.le_refl _)
theorem mx (a b : T) : max a b = a ∨ max a b = b := Std.max_eq_or
theorem mn (a b : T) : min a b = a ∨ min a b = b := Std.min_eq_or
grind_pattern high => max a b
grind_pattern low => min a b
grind_pattern mx => max a b
grind_pattern mn => min a b

/- Условие проверяется при каждом обгоне одной и той же головы очереди. -/
structure Bypass (T : Type) where
  lag : T
  est : T
  wall : T

def endWait (w : T) : List (Bypass T) → T
  | [] => w
  | e::es => endWait (w+e.lag) es

def Allowed (bound w : T) : List (Bypass T) → Prop
  | [] => True
  | e::es => w < e.wall ∧ w + e.est ≤ e.wall ∧ e.wall ≤ bound ∧ Allowed bound (w+e.lag) es

def over (e : Bypass T) := max 0 (e.lag-e.est)

def lastError : List (Bypass T) → T
  | [] => 0
  | [e] => over e
  | _::f::fs => lastError (f::fs)

theorem one_step {a b x y w z : T} (ha : a ≤ x) (hb : b ≤ y)
    (guard : w + min x y ≤ z) : w + min a b ≤ z := by grind

theorem sharp_guard (x y w z : T) :
   (∀ a b, a ≤ x → b ≤ y → w + min a b ≤ z) ↔ w + min x y ≤ z := by
  constructor
  · intro h
    exact h _ _ (Std.le_refl _) (Std.le_refl _)
  · intro h a b ha hb
    exact one_step ha hb h

theorem last_only (e : Bypass T) (es : List (Bypass T)) {w lim : T} (h : Allowed lim w (e::es)) :
    endWait w (e::es) ≤ lim + lastError (e::es) := by
  induction es generalizing w e with
  | nil =>
    simp only [Allowed] at h
    simp only [endWait,lastError,over]
    grind
  | cons f fs ih =>
    rw [endWait,lastError]
    exact ih f h.2.2.2

theorem head_age (es : List (Bypass T)) {w lim : T} (h : Allowed lim w es) :
    endWait w es ≤ max w (lim + lastError es) := by
  cases es with
  | nil => simp only [endWait]; grind
  | cons e es =>
    have H := last_only e es h
    grind

theorem no_error (es : List (Bypass T)) (h : ∀ e ∈ es, e.lag ≤ e.est) :
    lastError es = 0 := by
  induction es with
  | nil => rfl
  | cons e es ih =>
    cases es with
    | nil =>
      have he := h e (by simp)
      rw [lastError,over]
      grind
    | cons f fs =>
      rw [lastError]
      exact ih (by intro j hj; exact h j (List.mem_cons_of_mem _ hj))

theorem safe_repeated (es : List (Bypass T)) {w lim : T} (h : Allowed lim w es)
    (hgood : ∀ e ∈ es, e.lag ≤ e.est) : endWait w es ≤ max w lim := by
  have H := head_age es h
  rw [no_error es hgood,show lim+(0:T)=lim by grind] at H
  exact H

theorem missed : 5900 < (6000:Int) ∧ (5900:Int) + min 200 300 > 6000 := by decide

/- Начальное значение — длительность кандидата. Каждый дополнительный
   процесс может только приблизить следующее назначение. -/
def untilNext (p : T) : List T → T
 | [] => p
 | r::rs => min r (untilNext p rs)

inductive Below : List T → List T → Prop
 | nil : Below [] []
 | cons {x y : T} {xs ys} (le : x ≤ y) (more : Below xs ys) : Below (x::xs) (y::ys)

theorem itself (r : List T) : Below r r := by
   induction r with
   | nil => exact .nil
   | cons _ _ ih => exact .cons (Std.le_refl _) ih

theorem next_mono {p u : T} {r s : List T} (hp : p ≤ u) (hr : Below r s) :
    untilNext p r ≤ untilNext u s := by
  induction hr with
  | nil => exact hp
  | cons h _ ih => simp only [untilNext]; grind

theorem rectangle {L U : T} {lo hi : List T} (lu : L ≤ U) (low : Below lo hi) (w D : T) :
   (∀ p r, L ≤ p → p ≤ U → Below lo r → Below r hi → w + untilNext p r ≤ D)
        ↔ w + untilNext U hi ≤ D := by
  constructor
  · intro test
    exact test U hi lu (Std.le_refl _) low (itself hi)
  · intro ok p r _ hp _ hr
    have := next_mono hp hr
    grind

theorem unavoidable {L U : T} {lo hi : List T} (lu : L ≤ U) (low : Below lo hi) (w D : T) :
   (∀ p r, L ≤ p → p ≤ U → Below lo r → Below r hi → D < w + untilNext p r)
        ↔ D < w + untilNext L lo := by
  constructor
  · intro test
    exact test L lo (Std.le_refl _) lu (itself lo) low
  · intro late p r hp _ hr _
    have := next_mono hp hr
    grind

theorem best_is_enough {first w D : T} (other bounds : List T)
    (least : ∀ b ∈ bounds, first ≤ b)
    (test : D < w + untilNext first other) :
    ∀ b ∈ bounds, D < w + untilNext b other := by
   intro b hb
   have h := next_mono (least b hb) (itself other)
   grind

theorem elapsed {p u e : T} (busy : e < p) (valid : p ≤ u) : 0 < u-e ∧ p-e ≤ u-e := by
  grind

theorem sample_twice :
    untilNext (720:Int) [180,510] = 180 ∧
    untilNext (720:Int) [180,0,510] = 0 ∧
    untilNext (720:Int) [] = 720 := by decide

/-
  Для каждого вызванного обгоном опоздания выбираем одно задание,
  верхняя оценка которого позволила обгон. Оно уже запущено.
  Его предсказанный момент окончания фиксирован на всём запуске.
-/
structure Miss (T : Type) where
   now : T
   due : T
   next : T
   witness : Nat

def Valid (forecast actual : Nat → T) (e : Miss T) : Prop :=
  e.now < forecast e.witness ∧ forecast e.witness ≤ e.due ∧
  e.due < e.next ∧ e.next ≤ actual e.witness

def eventsInTime (es : List (Miss T)) :=
  es.Pairwise (fun i j => i.next ≤ j.now)

def unusual (forecast actual : Nat → T) (i : Nat) := max 0 (actual i-forecast i)
def delay (e : Miss T) := e.next-e.due

theorem missed_once {forecast actual : Nat → T} {es : List (Miss T)}
    (time : eventsInTime es) (ok : ∀ e ∈ es, Valid forecast actual e) :
    (es.map Miss.witness).Nodup := by
   unfold List.Nodup
   apply List.pairwise_map.mpr
   apply List.Pairwise.imp_of_mem _ time
   intro i j hi hj seq
   have a := ok i hi
   have b := ok j hj
   unfold Valid at a b
   intro eq
   rw [eq] at a
   grind

theorem charged {forecast actual : Nat → T} {e : Miss T}
    (h : Valid forecast actual e) :
    0 < delay e ∧ delay e ≤ unusual forecast actual e.witness := by
   unfold delay unusual
   unfold Valid at h
   grind

def totalBy {α : Type} (f : α → T) : List α → T
   | [] => 0
   | a::xs => f a + totalBy f xs

theorem joined {α : Type} (f : α → T) (x y : List α) :
    totalBy f (x++y) = totalBy f x + totalBy f y := by
   induction x with
   | nil => simp only [List.nil_append,totalBy]; grind
   | cons a xs ih => rw [List.cons_append,totalBy,totalBy,ih]; grind

theorem total_nonneg {α : Type} (f : α → T) (h : ∀ i, 0 ≤ f i) (x : List α) :
    0 ≤ totalBy f x := by
   induction x with
   | nil => exact Std.le_refl _
   | cons a xs ih => rw [totalBy]; have := h a; grind

theorem sum_injection {α : Type} (charge : Nat → T) (p : α → T) (index : α → Nat)
    (nn : ∀ i, 0 ≤ charge i) (xs : List α) (allJobs : List Nat)
    (uniq : (xs.map index).Nodup) (incl : ∀ x ∈ xs, index x ∈ allJobs)
    (bound : ∀ x ∈ xs, p x ≤ charge (index x)) :
    totalBy p xs ≤ totalBy charge allJobs := by
   induction xs generalizing allJobs with
   | nil => exact total_nonneg charge nn allJobs
   | cons x xs ih =>
     rw [List.map_cons,List.nodup_cons] at uniq
     obtain ⟨l,r,he⟩ := List.mem_iff_append.mp (incl x (by simp))
     subst allJobs
     have hl : ∀ a ∈ xs, index a ∈ l++r := by
       intro a ha
       have b := incl _ (List.mem_cons_of_mem _ ha)
       have ne : index a ≠ index x := fun e => uniq.1 (List.mem_map.mpr ⟨a,ha,e⟩)
       simpa [ne] using b
     have recBound := ih (l++r) uniq.2 hl (fun a ha => bound a (List.mem_cons_of_mem _ ha))
     rw [joined] at recBound
     have localBound := bound x (by simp)
     rw [totalBy,joined,totalBy]
     grind

theorem delay_sum {forecast actual : Nat → T} {es : List (Miss T)}
    (time : eventsInTime es) (ok : ∀ e ∈ es, Valid forecast actual e)
    (jobs : List Nat) (incl : ∀ e ∈ es, e.witness ∈ jobs) :
    totalBy delay es ≤ totalBy (unusual forecast actual) jobs := by
   exact sum_injection _ _ Miss.witness (fun _ => (high _ _).1) _ _
       (missed_once time ok) incl (fun e he => (charged (ok e he)).2)

theorem number_injection {α : Type} (p : α → Bool) (q : Nat → Bool) (index : α → Nat)
    (xs : List α) (allJobs : List Nat)
    (uniq : (xs.map index).Nodup) (incl : ∀ x ∈ xs, index x ∈ allJobs)
    (pick : ∀ x ∈ xs, p x = true → q (index x) = true) :
    (xs.filter p).length ≤ (allJobs.filter q).length := by
   induction xs generalizing allJobs with
   | nil => simp
   | cons x xs ih =>
     rw [List.map_cons,List.nodup_cons] at uniq
     obtain ⟨l,r,he⟩ := List.mem_iff_append.mp (incl x (by simp))
     subst allJobs
     have hl : ∀ a ∈ xs, index a ∈ l++r := by
       intro a ha
       have b := incl _ (List.mem_cons_of_mem _ ha)
       have ne : index a ≠ index x := fun e => uniq.1 (List.mem_map.mpr ⟨a,ha,e⟩)
       simpa [ne] using b
     have recBound := ih (l++r) uniq.2 hl (fun a ha => pick a (List.mem_cons_of_mem _ ha))
     rw [List.filter_append,List.length_append] at recBound
     have localBound := pick x (by simp)
     cases a : p x <;> cases b : q (index x) <;> simp [List.filter_append,a,b] <;> grind

theorem delay_count [DecidableLT T] {forecast actual : Nat → T} {es : List (Miss T)}
    (time : eventsInTime es) (ok : ∀ e ∈ es, Valid forecast actual e)
    (jobs : List Nat) (incl : ∀ e ∈ es, e.witness ∈ jobs) (z : T) :
    (es.filter (fun e => decide (z < delay e))).length ≤
       (jobs.filter (fun i => decide (z < unusual forecast actual i))).length := by
   apply number_injection _ _ Miss.witness _ _ (missed_once time ok) incl
   intro i h big
   have cmp := (charged (ok i h)).2
   simp at big ⊢
   grind

theorem create_witness {forecast actual : Nat → T} {now due next : T}
    (i : Nat) (fresh : now < forecast i) (pass : forecast i ≤ due)
    (over : due < next) (earliest : next ≤ actual i) :
    Valid forecast actual ⟨now,due,next,i⟩ := ⟨fresh,pass,over,earliest⟩

theorem stale_twice :
    let a : Miss Int := ⟨0,3,5,7⟩
    let b : Miss Int := ⟨5,7,9,7⟩
    a.next ≤ b.now ∧ (2:Int) ≤ a.due ∧ (2:Int) ≤ b.due ∧
       a.due < a.next ∧ b.due < b.next ∧ a.witness=b.witness ∧ ¬b.now < 2 := by decide

/- Отдельная задача. Условие правильного порядка пары и подсчёт исключительных рангов. -/
/- Ошибки e записаны в логарифмах. Условие использует разность,
   поэтому общий множитель прогноза в пределах блока сокращается. -/
theorem spread_sign {trueA trueB predA predB low high radius : T}
    (upper : predA-trueA ≤ high) (lower : low ≤ predB-trueB)
    (range : high-low ≤ radius) (select : radius < predA-predB) :
    trueB < trueA := by grind

theorem directed_sign {trueA trueB predA predB radius : T}
    (diff : (predA-trueA)-(predB-trueB) ≤ radius)
    (select : radius < predA-predB) : trueB < trueA := by grind

theorem same_bias (x y b : T) : (x+b)-(y+b) = x-y := by grind

/-
  Неравенство для рангов детерминировано. Для вероятностного вывода отдельно
  нужна обменность оценок на уровне заранее определённых блоков.
-/
variable [DecidableLT T] [DecidableLE T]

def smaller (xs : List T) (y : T) := (xs.filter (fun x => decide (x < y))).length

def misses (xs : List T) (k : Nat) (y : T) : Bool := decide (k ≤ smaller xs y)

theorem shrink {p q : T → Bool} (xs : List T) (h : ∀ i ∈ xs, p i = true → q i = true) :
     (xs.filter p).length ≤ (xs.filter q).length := by
   induction xs with
   | nil => simp
   | cons x xs ih =>
     have t := ih (fun i hi => h i (by simp [hi]))
     have hh := h x (by simp)
     cases a : p x <;> cases b : q x <;> simp [a,b] <;> grind

theorem rank_of_miss {cal : List T} {test cut : T} {k : Nat}
    (coverage : k ≤ (cal.filter (fun x => decide (x ≤ cut))).length) (fail : cut < test) :
    misses (test::cal) k test = true := by
  have cmp := shrink (p:=fun x => decide (x ≤ cut)) (q:=fun x => decide (x < test)) cal
     (by intro i hi le; simp at le ⊢; grind)
  have no : ¬test < test := by grind
  unfold misses smaller
  simp [no]
  omega

theorem rank_count (xs : List T) (order : xs.Pairwise (· ≤ ·))
     (k : Nat) (len : k ≤ xs.length) :
     (xs.filter (misses xs k)).length + k ≤ xs.length := by
   induction xs generalizing k with
   | nil => simp at len; simp [len]
   | cons x xs ih =>
     cases k with
     | zero => simpa using List.length_filter_le (misses (x::xs) 0) (x::xs)
     | succ k =>
       obtain ⟨floor,tail⟩ := List.pairwise_cons.mp order
       have t := ih tail k (by simpa using len)
       have none : ((x::xs).filter (fun a => decide (a < x))) = [] := by
         apply List.filter_eq_nil_iff.mpr
         intro a ha
         rcases List.mem_cons.mp ha with rfl|hin
         · simp; grind
         · have fe := floor a hin
           simp; grind
       have n : misses (x::xs) (k+1) x = false := by simp [misses,smaller,none]
       have comp := shrink (p:=misses (x::xs) (k+1)) (q:=misses xs k) xs (by
          intro y _ h
          unfold misses smaller at h ⊢
          by_cases hxy : x < y <;> simp [hxy] at h ⊢ <;> omega)
       rw [List.filter_cons]
       simp only [n,Bool.false_eq_true,ite_false,List.length_cons]
       omega

theorem in_population {cal population : List T} {test cut : T} {k : Nat}
    (same : (test::cal).Perm population)
    (coverage : k ≤ (cal.filter (fun x => decide (x ≤ cut))).length) (fail : cut < test) :
    misses population k test = true := by
   have h := rank_of_miss coverage fail
   have eq := (same.filter (fun x => decide (x < test))).length_eq
   unfold misses smaller at h ⊢
   rw [← eq]
   exact h

theorem batch_example (xs : List T) (order : xs.Pairwise (· ≤ ·))
     (len : xs.length=201) : (xs.filter (misses xs 191)).length ≤ 10 := by
  have bound := rank_count xs order 191 (by omega)
  omega

/-
  Разложение потерь по всем запускам. До первого наблюдения старейшим
  ожидание уже могло превысить срок. Другая часть появляется после обгона.
  f может быть, например, штрафом за превышение произвольного уровня.
-/
def Cutoff (D w : T) : List (Bypass T) → Prop
 | [] => True
 | e::es => w < D ∧ Cutoff D (w+e.lag) es

def through (D w : T) : List (Bypass T) → T
 | [] => 0
 | e::es => max 0 (w+e.lag-D) + through D (w+e.lag) es

theorem guarded_stops {D w : T} (es : List (Bypass T)) (guard : Allowed D w es) :
    Cutoff D w es := by
   induction es generalizing w with
   | nil => trivial
   | cons e es ih =>
     have h := ih guard.2.2.2
     rw [Cutoff]
     exact ⟨by have := guard.1; have := guard.2.2.1; grind,h⟩

theorem split_wait {D w : T} (es : List (Bypass T)) (stop : Cutoff D w es)
    (f : T → T) (zero : f 0=0) :
    f (max 0 (endWait w es-D)) = f (max 0 (w-D)) + f (through D w es) := by
   induction es generalizing w with
   | nil => rw [endWait,through,zero]; grind
   | cons e es ih =>
     have old : max 0 (w-D) = 0 := by have := stop.1; grind
     rw [through,endWait,old,zero]
     have h := ih stop.2
     clear ih
     have zeroLeft : ∀ a : T, 0+a=a := by intro a; grind
     have zeroRight : ∀ a : T, a+0=a := by intro a; grind
     cases es with
     | nil =>
       rw [through,endWait,zeroLeft,zeroRight]
     | cons b bs =>
       have step := stop.2.1
       have safe : max 0 (w+e.lag-D)=0 := by grind
       rw [safe,zero] at h
       rw [safe,zeroLeft,zeroLeft]
       rw [zeroLeft] at h
       exact h

structure Head (T : Type) where
   first : T
   steps : List (Bypass T)

def before (D : T) (h : Head T) := max 0 (h.first-D)
def after (D : T) (h : Head T) := through D h.first h.steps
def totalLate (D : T) (h : Head T) := max 0 (endWait h.first h.steps-D)

theorem split_all (D : T) (hs : List (Head T))
    (stop : ∀ h ∈ hs, Cutoff D h.first h.steps) (f : T → T) (zero : f 0=0) :
    totalBy (fun h => f (totalLate D h)) hs =
      totalBy (fun h => f (before D h)) hs + totalBy (fun h => f (after D h)) hs := by
   induction hs with
   | nil => simp only [totalBy]; grind
   | cons h hs ih =>
     have p : f (totalLate D h) = f (before D h) + f (after D h) :=
        split_wait h.steps (stop h (by simp)) f zero
     have next := ih (fun i hin => stop i (by simp [hin]))
     rw [totalBy,totalBy,totalBy,p,next]
     grind

theorem monotone_loss {forecast actual : Nat → T} {es : List (Miss T)}
    (time : eventsInTime es) (ok : ∀ e ∈ es, Valid forecast actual e)
    (jobs : List Nat) (incl : ∀ e ∈ es, e.witness ∈ jobs) (f : T → T)
    (zero : f 0=0) (mono : ∀ x y, 0 ≤ x → x ≤ y → f x ≤ f y) :
    totalBy (fun e => f (delay e)) es ≤
       totalBy (fun i => f (unusual forecast actual i)) jobs := by
   refine sum_injection (fun i => f (unusual forecast actual i)) (fun e => f (delay e)) Miss.witness ?_ es jobs (missed_once time ok) incl ?_
   · intro i
     have nn : 0 ≤ unusual forecast actual i := (high _ _).1
     have h := mono 0 _ (Std.le_refl _) nn
     rw [zero] at h
     exact h
   · intro e he
     have h := charged (ok e he)
     exact mono _ _ (by grind) h.2

theorem exposure (D : T) (hs : List (Head T)) (stop : ∀ h ∈ hs, Cutoff D h.first h.steps)
    {forecast actual : Nat → T} {es : List (Miss T)} (time : eventsInTime es)
    (ok : ∀ e ∈ es, Valid forecast actual e) (jobs : List Nat)
    (incl : ∀ e ∈ es, e.witness ∈ jobs) (f : T → T)
    (zero : f 0=0) (mono : ∀ x y, 0 ≤ x → x ≤ y → f x ≤ f y)
    (accounted : totalBy (fun h => f (after D h)) hs = totalBy (fun e => f (delay e)) es) :
    totalBy (fun h => f (totalLate D h)) hs ≤
       totalBy (fun h => f (before D h)) hs +
       totalBy (fun i => f (unusual forecast actual i)) jobs := by
   rw [split_all D hs stop f zero,accounted]
   exact OrderedAdd.add_le_add (Std.le_refl _) (monotone_loss time ok jobs incl f zero mono)

end Protection
