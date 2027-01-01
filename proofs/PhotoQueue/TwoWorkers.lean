/-
Два одинаковых исполнителя. Все задания группы уже доступны.
duo a b q вычисляет сумму стартов из состояния a ≤ b.
Вне формул логарифмических прогнозов арифметика не использует округление.
Основные теоремы — finite_exact, three_cost, corrected_test, worst_pair, group_identity.
Lean 4.36.0, только Init. Единица времени произвольна.
-/
import Init
open Lean.Grind
namespace TwoWorkers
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

local notation "V" => List T
local notation "Job" => T × T
local notation "Jobs" => List (T × T)

def copies (a : T) : Nat → T
  | 0 => 0
  | n+1 => a + copies a n

theorem copies_le {a b : T} (h : a ≤ b) (n : Nat) :
    copies a n ≤ copies b n := by
  induction n with
  | zero => exact Std.le_refl _
  | succ n ih => exact OrderedAdd.add_le_add h ih

set_option maxHeartbeats 650000

/- Для Extends l p истинные длительности p покомпонентно не меньше l. -/
def duo (a b : T) : V → T
 | [] => 0
 | p::q => a + duo (min (a+p) b) (max (a+p) b) q

def serial (a : T) : V → T
 | [] => 0
 | p::q => a + serial (a+p) q

def total : V → T
 | [] => 0
 | p::q => p + total q

inductive Extends : V → V → Prop
 | nil : Extends [] []
 | cons {x y : T} {xs ys : V} (h : x ≤ y) (tail : Extends xs ys) : Extends (x::xs) (y::ys)

theorem ext_self (q : V) : Extends q q := by
  induction q with
  | nil => exact .nil
  | cons _ _ ih => exact .cons (Std.le_refl _) ih

theorem serial_diff (a u : T) (q : V) : serial u q - serial a q = copies (u-a) q.length := by
  induction q generalizing a u with
  | nil => simp only [serial,copies,List.length_nil]; grind
  | cons p q ih =>
    have e := ih (a+p) (u+p)
    rw [show u+p-(a+p) = u-a by grind] at e
    simp only [serial,List.length_cons,copies]
    grind

theorem mono_deviation {l p : V} (hlp : Extends l p) {a b c d u v : T}
    (h1 : c-a ≤ v-u) (h2 : d-b ≤ v-u) :
    duo c d p - duo a b l ≤ serial v p - serial u l := by
  induction hlp generalizing a b c d u v with
  | nil => simp only [duo,serial]; grind
  | @cons e f es fs h _ ih =>
    have hh := ih (a:=min (a+e) b) (b:=max (a+e) b) (c:=min (c+f) d) (d:=max (c+f) d)
      (u:=u+e) (v:=v+f) (by grind) (by grind)
    simp only [duo,serial]
    grind

theorem cap_duo (q : V) {a b c d m : T} (h1 : c-a ≤ m) (h2 : d-b ≤ m) :
    duo c d q - duo a b q ≤ copies m q.length := by
  have b := mono_deviation (ext_self q) (u:=0) (v:=m) (a:=a) (b:=b) (c:=c) (d:=d)
    (by grind) (by grind)
  rw [serial_diff,show m-0=m by grind] at b
  exact b

theorem serial_higher (a b : T) (q : V) : duo a b q ≤ serial a q := by
  induction q generalizing a b with
  | nil => exact Std.le_refl _
  | cons p q ih =>
    have bound := ih (min (a+p) b) (max (a+p) b)
    have h := serial_diff (min (a+p) b) (a+p) q
    have hc := copies_le (show (0:T) ≤ (a+p)-min (a+p) b by grind) q.length
    have zer : ∀ i, copies (0:T) i = 0 := by
      intro i
      induction i with
      | zero => rfl
      | succ _ k => rw [copies,k]; grind
    rw [zer] at hc
    simp only [serial,duo]
    grind

theorem serial_eq {a b : T} {q : V} (pos : ∀ z ∈ q, (0:T) ≤ z)
    (enough : a + total q ≤ b) : duo a b q = serial a q := by
  induction q generalizing a b with
  | nil => rfl
  | cons p q ih =>
    have nn : ∀ z ∈ q, (0:T) ≤ z := fun z hz => pos z (by simp [hz])
    have mass : (0:T) ≤ total q := by
      clear ih enough pos
      induction q with
      | nil => exact Std.le_refl _
      | cons x q ih =>
        have hx := nn x (by simp)
        have hq := ih (fun z hz => nn z (by simp [hz]))
        rw [total]; grind
    rw [total] at enough
    rw [duo,serial,show min (a+p) b=a+p by grind, show max (a+p) b=b by grind]
    rw [ih nn (by grind)]

def finitePenalty (a b c d : T) (l : V) : T :=
  max (duo c d l - serial a l) (c-a+(d-b) + copies (max (c-a) (d-b)) (l.length-2))

/- Либо оба работника уже получили задание, либо первый обрабатывает очередь один. -/
theorem case_duo (a b c d : T) (p u : T) (r : V) :
    duo c d (p::u::r) - duo a b (p::u::r) ≤
      c-a + (d-b) + copies (max (c-a) (d-b)) r.length ∨
    duo a b (p::u::r) = serial a (p::u::r) := by
  induction r generalizing a b c d p u with
  | nil =>
    simp only [duo,serial,List.length_nil,copies]
    grind
  | cons w r ih =>
    let x := min (a+p) b
    let y := max (a+p) b
    let z := min (c+p) d
    let t := max (c+p) d
    let M := max (c-a) (d-b)
    have h1 : z-x ≤ M := by unfold x z M; grind
    have h2 : t-y ≤ M := by unfold y t M; grind
    have balance : z-x+(t-y)=c-a+(d-b) := by unfold x y z t; grind
    by_cases next : b ≤ a+p
    · have h : z-x ≤ d-b := by unfold z x; grind
      have later := cap_duo (w::r) (a:=min (x+u) y) (b:=max (x+u) y)
        (c:=min (z+u) t) (d:=max (z+u) t) (m:=M) (by grind) (by grind)
      left
      change c+(z+duo (min (z+u) t) (max (z+u) t) (w::r)) - (a+(x+duo (min (x+u) y) (max (x+u) y) (w::r))) ≤ c-a+(d-b)+copies M (w::r).length
      grind
    · rcases ih x y z t u w with h|h
      · have comp := copies_le (show max (z-x) (t-y) ≤ M by grind) r.length
        left
        change c+duo z t (u::w::r) - (a+duo x y (u::w::r)) ≤ c-a+(d-b)+copies M (r.length+1)
        rw [copies]
        have hcap : c-a ≤ M := (high _ _).1
        grind
      · right
        change a+duo x y (u::w::r) = a+serial (a+p) (u::w::r)
        have ex : x=a+p := by unfold x; grind
        rw [h,ex]

theorem finite_upper {l p : V} (ext : Extends l p) (len : 2 ≤ l.length)
    (a b c d : T) : duo c d p - duo a b p ≤ finitePenalty a b c d l := by
  have cmp := mono_deviation ext (a:=c) (b:=d) (c:=c) (d:=d) (u:=a) (v:=a)
    (by grind) (by grind)
  have he : l.length = p.length := by
    clear len cmp
    induction ext with
    | nil => rfl
    | cons _ _ ih => simp [ih]
  unfold finitePenalty
  rw [he] at len ⊢
  match p with
  | [] => simp at len
  | [_] => simp at len
  | x::y::q =>
    have h := case_duo a b c d x y q
    simp only [List.length_cons]
    grind

/- Для точности верхних оценок длительности могут быть сколь угодно большими. -/
theorem giant_first (a b c d t u : T) (l : V)
    (pos : ∀ i ∈ u::l, (0:T) ≤ i) :
    ∃ p, Extends (t::u::l) p ∧
      duo c d p - duo a b p = c-a + (d-b) + copies (d-b) l.length := by
  let z := max (max t 0) (max (b-a) (d-c) + max 0 (total (u::l)))
  have hz : t ≤ z := by unfold z; grind
  have ha : b ≤ a+z := by unfold z; grind
  have hc : d ≤ c+z := by unfold z; grind
  have s1 := serial_eq (a:=b) (b:=a+z) pos (by unfold z; grind)
  have s2 := serial_eq (a:=d) (b:=c+z) pos (by unfold z; grind)
  refine ⟨z::u::l, .cons hz (ext_self _),?_⟩
  change c+duo (min (c+z) d) (max (c+z) d) (u::l) - (a+duo (min (a+z) b) (max (a+z) b) (u::l)) = _
  rw [show min (a+z) b=b by grind, show max (a+z) b=a+z by grind,
    show min (c+z) d=d by grind, show max (c+z) d=c+z by grind,s1,s2]
  have h := serial_diff b d (u::l)
  rw [List.length_cons,copies] at h
  grind

theorem giant_second (a b c d t u : T) (l : V)
    (pos : ∀ i ∈ l, (0:T) ≤ i) :
    ∃ p, Extends (t::u::l) p ∧
      duo c d p - duo a b p = c-a + (d-b) + copies (c-a) l.length := by
  let z := max t (max (b-a) (d-c))
  let v := max u (max (a+z-b) (c+z-d) + max 0 (total l))
  have hz : t ≤ z := by unfold z; grind
  have hv : u ≤ v := by unfold v; grind
  have ha : b ≤ a+z := by unfold z; grind
  have hc : d ≤ c+z := by unfold z; grind
  have hb : a+z ≤ b+v := by unfold v; grind
  have hd : c+z ≤ d+v := by unfold v; grind
  have s1 := serial_eq (a:=a+z) (b:=b+v) pos (by unfold v; grind)
  have s2 := serial_eq (a:=c+z) (b:=d+v) pos (by unfold v; grind)
  refine ⟨z::v::l,.cons hz (.cons hv (ext_self _)),?_⟩
  simp only [duo, show min (a+z) b=b by grind, show max (a+z) b=a+z by grind,
    show min (c+z) d=d by grind, show max (c+z) d=c+z by grind,
    show min (b+v) (a+z)=a+z by grind,show max (b+v) (a+z)=b+v by grind,
    show min (d+v) (c+z)=c+z by grind,show max (d+v) (c+z)=d+v by grind,s1,s2]
  have h := serial_diff (a+z) (c+z) l
  rw [show (c+z)-(a+z) = c-a by grind] at h
  grind

theorem finite_exact {l : V} (hn : ∀ i ∈ l, (0:T) ≤ i) (len : 2 ≤ l.length)
    (a b c d C : T) :
    finitePenalty a b c d l ≤ C ↔ ∀ p : V, Extends l p → duo c d p - duo a b p ≤ C := by
  constructor
  · intro test p ext
    exact Std.le_trans (finite_upper ext len a b c d) test
  · intro h
    match l with
    | [] => simp at len
    | [_] => simp at len
    | u::v::q =>
      have sl := h _ (ext_self _)
      have ser := serial_higher a b (u::v::q)
      have pos : ∀ i ∈ v::q, (0:T) ≤ i := fun i hi => hn _ (by simp [hi])
      obtain ⟨p,hp,e⟩ := giant_first a b c d u v q pos
      obtain ⟨p',hp',e'⟩ := giant_second a b c d u v q (fun i hi => pos _ (by simp [hi]))
      have f := h p hp
      have g := h p' hp'
      rw [e] at f
      rw [e'] at g
      unfold finitePenalty
      rw [show (u::v::q).length-2=q.length by simp]
      rcases mx (c-a) (d-b) with e|e <;> rw [e] <;> grind

/- A и B занимают первые два места. Аргумент t означает остаток второго исполнителя. -/
def e1 (a b t : T) := min (min a t + b) (max a t)
def e2 (a b t : T) := max (min a t + b) (max a t)
def benefit (a b t : T) : Nat → T
  | 0 => min a t - min b t
  | h+1 => min a t - min b t + (e1 a b t - e1 b a t) -
    copies (max (e1 b a t - e1 a b t) (e2 b a t - e2 a b t)) h

theorem balance_pair (a b t : T) :
    e2 b a t - e2 a b t = e1 a b t - e1 b a t := by
  unfold e1 e2
  grind

theorem triple {a b t : T} (ha : 0 ≤ a) (hb : 0 ≤ b) (ht : 0 ≤ t) :
    benefit a b t 1 = max (-t) (min t (a-b)) := by
  simp only [benefit,e1,copies]
  grind

theorem triple_intervals {l u k v r s : T}
    (hl : 0 ≤ l) (hu : l ≤ u) (hk : 0 ≤ k) (hv : k ≤ v) (hr : 0 ≤ r) (hs : r ≤ s) :
    (∀ a b t : T, l ≤ a → a ≤ u → k ≤ b → b ≤ v → r ≤ t → t ≤ s → 0 < benefit a b t 1)
      ↔ v < l ∧ 0 < r := by
  constructor
  · intro test
    have q := test l v r (Std.le_refl _) hu hv (Std.le_refl _) (Std.le_refl _) hs
    rw [triple hl (by grind) hr] at q
    grind
  · rintro ⟨h,h'⟩ a b t la _ kb bv rt _
    rw [triple (by grind) (by grind) (by grind)]
    grind

theorem pair_need {a b t : T} {h : Nat} (good : 0 < benefit a b t (h+2)) :
    b < a ∧ b < t := by
  have bal := balance_pair a b t
  let G := max (e1 b a t - e1 a b t) (e2 b a t - e2 a b t)
  have nn : 0 ≤ G := by unfold G; grind
  have cc : 0 ≤ copies G h := by
    clear good
    induction h with
    | zero => exact Std.le_refl _
    | succ i ih => rw [copies]; grind
  change 0 < min a t-min b t+(e1 a b t-e1 b a t)-copies G (h+1) at good
  rw [copies] at good
  have h2 : e1 a b t - e1 b a t ≤ G := by unfold G; grind
  grind

theorem pair_narrow {a b t : T} (h : Nat) (hb : 0 ≤ b) (ba : b ≤ a) (bt : b ≤ t) :
    benefit a b t (h+2) = min a t-b-copies (min b (max 0 (a-t))) h := by
  have bal := balance_pair a b t
  have e : e1 a b t-e1 b a t = min b (max 0 (a-t)) := by unfold e1; grind
  have g : max (e1 b a t-e1 a b t) (e2 b a t-e2 a b t) = min b (max 0 (a-t)) := by grind
  rw [benefit, g, copies, e]
  grind

theorem zeros_copy (h : Nat) : copies (0:T) h = 0 := by
  induction h with
  | zero => rfl
  | succ h ih => rw [copies,ih]; grind

theorem corrected_test {l u k v r s : T} (h : Nat)
    (hl : 0 ≤ l) (hu : l ≤ u) (hk : 0 ≤ k) (hv : k ≤ v) (hr : 0 ≤ r) (hs : r ≤ s) :
    (∀ a b t : T, l ≤ a → a ≤ u → k ≤ b → b ≤ v → r ≤ t → t ≤ s → 0 < benefit a b t (h+2))
      ↔ v < l ∧ v + copies (min v (max 0 (u-r))) h < r := by
  constructor
  · intro cond
    obtain ⟨hvl,hvr⟩ := pair_need (cond l v r (Std.le_refl _) hu hv (Std.le_refl _) (Std.le_refl _) hs)
    have h2 := cond u v r hu (Std.le_refl _) hv (Std.le_refl _) (Std.le_refl _) hs
    rw [pair_narrow h (by grind) (by grind) (by grind)] at h2
    grind
  · rintro ⟨hvl,hbudget⟩ a b t ha hau hb hbv ht hts
    have hc := copies_le (show (0:T) ≤ min v (max 0 (u-r)) by grind) h
    rw [zeros_copy] at hc
    rw [pair_narrow h (by grind) (by grind) (by grind)]
    by_cases h0 : a ≤ t
    · rw [show min b (max 0 (a-t)) = 0 by grind,zeros_copy]
      grind
    · have hmono := copies_le (show min b (max 0 (a-t)) ≤ min v (max 0 (u-r)) by grind) h
      grind

/- Связь выражения benefit с суммой стартов дуэта исполнителей. -/
theorem duo_pair (a b t : T) (q : V) :
    duo 0 t (a::b::q) = min a t + duo (e1 a b t) (e2 a b t) q := by
  rw [duo,show (0:T)+a=a by grind,duo]
  unfold e1 e2
  grind

theorem duo_bound_head {a b c d : T} (p : T) (q : V) :
    duo c d (p::q) - duo a b (p::q) ≤ c-a + copies (max (c-a) (d-b)) q.length := by
  have hh := cap_duo q (a:=min (a+p) b) (b:=max (a+p) b)
    (c:=min (c+p) d) (d:=max (c+p) d) (m:=max (c-a) (d-b)) (by grind) (by grind)
  rw [duo,duo]
  grind

theorem pair_sound (a b t : T) (q : V) :
    benefit a b t q.length ≤ duo 0 t (a::b::q) - duo 0 t (b::a::q) := by
  rw [duo_pair,duo_pair]
  cases q with
  | nil => simp only [benefit,List.length_nil,duo]; grind
  | cons p q =>
    have h := duo_bound_head (a:=e1 a b t) (b:=e2 a b t) (c:=e1 b a t) (d:=e2 b a t) p q
    rw [List.length_cons,benefit]
    grind

theorem three_cost {a b t : T} (ha : 0 ≤ a) (hb : 0 ≤ b) (ht : 0 ≤ t) (z : T) :
   duo 0 t [a,b,z]-duo 0 t [b,a,z] = max (-t) (min t (a-b)) := by
  rw [duo_pair,duo_pair,← triple ha hb ht]
  simp only [duo,benefit,copies]
  grind

theorem busy_only {a b t : T} (ha : 0 ≤ a) (hb : 0 ≤ b) (ht : 0 < t) (z : T) :
    duo 0 t [b,a,z] < duo 0 t [a,b,z] ↔ b < a := by
  have h := three_cost ha hb (show 0 ≤ t by grind) z
  grind

theorem check_three :
    duo (0:Int) 2 [7,3,9] - duo 0 2 [3,7,9] = 2 := by decide

/- Худший случай достигается на общем продолжении с неотрицательными длительностями. -/
def emptyFloor : Nat → V
  | 0 => []
  | n+1 => 0 :: emptyFloor n

theorem floor_facts (n : Nat) :
    (emptyFloor n : V).length = n ∧ ∀ z ∈ (emptyFloor n : V), 0 ≤ z := by
   induction n with
   | zero => simp [emptyFloor]
   | succ n ih =>
     rw [emptyFloor]
     exact ⟨by simp [ih.1], by
       intro z hz
       rcases List.mem_cons.mp hz with rfl|hin
       · exact Std.le_refl _
       · exact ih.2 _ hin⟩

theorem flat_diff {x y u v : T} (h1 : x ≤ y) (h2 : u ≤ v) (n : Nat) :
    duo u v (emptyFloor n) - duo x y (emptyFloor n) = copies (u-x) n := by
   induction n with
   | zero => simp only [emptyFloor,duo,copies]; grind
   | succ n ih =>
     rw [emptyFloor,duo,duo,copies,
        show min (x+0) y=x by grind, show max (x+0) y=y by grind,
        show min (u+0) v=u by grind, show max (u+0) v=v by grind]
     grind

theorem pair_witness (a b t : T) (n : Nat) :
    ∃ q : V, q.length = n ∧ (∀ z ∈ q, 0 ≤ z) ∧
        duo 0 t (a::b::q) - duo 0 t (b::a::q) = benefit a b t n := by
   match n with
   | 0 =>
     refine ⟨[],rfl,by simp,?_⟩
     rw [duo_pair,duo_pair]
     simp only [benefit,duo]; grind
   | 1 =>
     refine ⟨[0],rfl,by simp,?_⟩
     rw [duo_pair,duo_pair]
     simp only [benefit,duo,copies]; grind
   | h+2 =>
     let x := e1 a b t
     let y := e2 a b t
     let u := e1 b a t
     let v := e2 b a t
     have pos := (floor_facts (T:=T) h).2
     have len := (floor_facts (T:=T) h).1
     have ext : ∃ q : V, Extends (0::0::emptyFloor h) q ∧
          duo u v q - duo x y q = (u-x)+copies (max (u-x) (v-y)) (h+1) := by
       rcases mx (u-x) (v-y) with e|e
       · rw [e]
         have h1 : x ≤ y := by unfold x y e1 e2; grind
         have h2 : u ≤ v := by unfold u v e1 e2; grind
         refine ⟨emptyFloor (h+2),ext_self _,?_⟩
         rw [flat_diff h1 h2,copies]
       · rw [e]
         have pn : ∀ i ∈ (0 :: emptyFloor h : V), 0 ≤ i := by
           intro i hi
           rcases List.mem_cons.mp hi with rfl|hi
           · exact Std.le_refl _
           · exact pos _ hi
         obtain ⟨q,hq,eq⟩ := giant_first x y u v 0 0 (emptyFloor h) pn
         rw [len] at eq
         refine ⟨q,hq,?_⟩
         rw [copies]
         grind
     obtain ⟨q,hq,eq⟩ := ext
     have facts : ∀ {l p : V}, Extends l p → (∀ i ∈ l, 0 ≤ i) →
          l.length=p.length ∧ (∀ i ∈ p, 0 ≤ i) := by
       intro l p e nn
       induction e with
       | nil => simp
       | @cons s t l p h _ ih =>
         have k := ih (fun i hi => nn _ (by simp [hi]))
         refine ⟨by simp [k.1], ?_⟩
         intro i hi
         rcases List.mem_cons.mp hi with rfl|hi
         · exact Std.le_trans (nn _ (by simp)) h
         · exact k.2 _ hi
     have ok := facts hq (by simpa only [emptyFloor] using (floor_facts (T:=T) (h+2)).2)
     refine ⟨q, by simpa [len] using ok.1.symm, ok.2,?_⟩
     rw [duo_pair,duo_pair,benefit]
     unfold x y u v at eq
     grind

theorem worst_pair (a b t : T) (n : Nat) :
    0 < benefit a b t n ↔ ∀ q : V, q.length = n → (∀ z ∈ q, 0 ≤ z) →
      duo 0 t (b::a::q) < duo 0 t (a::b::q) := by
   constructor
   · intro good q e _
     have s := pair_sound a b t q
     rw [e] at s
     grind
   · intro all
     obtain ⟨q,l,p,eq⟩ := pair_witness a b t n
     have h := all q l p
     grind

/- Разность загрузок, границы для каждого снимка и числовой пример. -/
def band (a b : T) : V → T
 | [] => b-a
 | p::q => band (min (a+p) b) (max (a+p) b) q

def avail (a b : T) : V → T
 | [] => a
 | p::q => avail (min (a+p) b) (max (a+p) b) q

theorem conservation (a b : T) (q : V) :
    avail a b q + avail a b q + band a b q = a+b+total q := by
  induction q generalizing a b with
  | nil => simp only [avail,band,total]; grind
  | cons p q ih =>
    rw [avail,band,total,ih]
    grind

theorem gap_band {a b p r s l u : T}
    (h1 : r ≤ b-a) (h2 : b-a ≤ s) (h3 : l ≤ p) (h4 : p ≤ u) :
    max 0 (max (r-u) (l-s)) ≤ max (a+p) b - min (a+p) b ∧
    max (a+p) b - min (a+p) b ≤ max (s-l) (u-r) := by
  grind

theorem prefix_bound {a b s t lower upper imbalance : T} {q p : V}
    (earliest : s ≤ avail a b q) (latest : avail a b p ≤ t)
    (work_diff : imbalance ≤ total q - total p)
    (fq : band a b q ≤ upper) (pp : lower ≤ band a b p) :
    max ((s-t)+(s-t)) (imbalance + lower - upper) ≤
      (avail a b q - avail a b p)+(avail a b q - avail a b p) := by
  have f := conservation a b q
  have g := conservation a b p
  grind

theorem wait_cap {a b s t l u incoming budget : T} {f p : V}
    (earliest : s ≤ avail a b f) (latest : avail a b p ≤ t)
    (work_diff : total p - total f ≤ incoming)
    (ff : band a b f ≤ u) (pp : l ≤ band a b p)
    (test : min ((t-s)+(t-s)) (incoming+u-l) ≤ budget+budget) :
    avail a b p ≤ avail a b f + budget := by
  have h := conservation a b f
  have k := conservation a b p
  grind

theorem remove_common (a b c d lo hi : T)
    (f : a = b+c) (p : d = b+hi) (h : lo ≤ c) :
    lo-hi ≤ a-d := by grind

theorem sample_min :
   finitePenalty (0:Int) 100 50 50 [20,20,20,20,20,20] = 200 ∧
   duo (50:Int) 50 [100,180,20,20,20,20] - duo 0 100 [100,180,20,20,20,20] = 200 := by
  decide

/- Вклад длительности и дисбаланса, сумма наибольших неблагоприятных отклонений. -/
def skewSum (a b : T) : V → T
 | [] => 0
 | p::q => b-a + skewSum (min (a+p) b) (max (a+p) b) q

theorem serial_identity (a b : T) (q : V) :
    duo a b q + duo a b q + skewSum a b q = serial (a+b) q := by
  induction q generalizing a b with
  | nil => simp only [duo,serial,skewSum]; grind
  | cons p q ih =>
    have h := ih (min (a+p) b) (max (a+p) b)
    rw [show min (a+p) b + max (a+p) b = a+b+p by grind] at h
    simp only [duo,serial,skewSum]
    grind

theorem group_identity (a b : T) {f p : V} (e : f.length=p.length) :
    (duo a b f-duo a b p)+(duo a b f-duo a b p) =
      serial 0 f - serial 0 p + (skewSum a b p-skewSum a b f) := by
  have t := serial_identity a b p
  have s := serial_identity a b f
  have v := serial_diff 0 (a+b) f
  rw [e] at v
  have u := serial_diff 0 (a+b) p
  grind

theorem positive_total {x : V} (n : ∀ i ∈ x, (0:T) ≤ i) : 0 ≤ total x := by
  induction x with
  | nil => exact Std.le_refl _
  | cons a xs ih =>
    have hh := n a (by simp)
    have h := ih (fun i hi => n i (by simp [hi]))
    rw [total]
    grind

theorem worst_subset {x z : V} (n : ∀ i ∈ x, (0:T) ≤ i) (ord : x.Pairwise (· ≥ ·))
    (sub : z.Sublist x) {g : Nat} (cap : z.length ≤ g) :
    total z ≤ total (x.take g) := by
  induction g generalizing x z with
  | zero =>
    have hz : z = [] := by simpa using cap
    rw [hz,List.take_zero]
    exact Std.le_refl _
  | succ g ih =>
    cases z with
    | nil => exact positive_total (fun i hi => n i (List.mem_of_mem_take hi))
    | cons t ts =>
      cases x with
      | nil => simp at sub
      | cons a xs =>
        obtain ⟨le,tail⟩ := List.pairwise_cons.mp ord
        have hmem : t ∈ a::xs := sub.subset (by simp)
        have hta : t ≤ a := by
          rcases List.mem_cons.mp hmem with eq|hin
          · exact Std.le_of_eq eq
          · exact le t hin
        have hs : ts.Sublist xs := sub.tail
        have rem := ih (fun i hi => n i (by simp [hi])) tail hs (by simpa using cap)
        rw [List.take_succ_cons,total,total]
        exact OrderedAdd.add_le_add hta rem

theorem gamma_sound (a b : T) {f p x z : V} (e : f.length=p.length)
    (n : ∀ i ∈ x, (0:T) ≤ i) (ord : x.Pairwise (· ≥ ·)) (sub : z.Sublist x) {g : Nat}
    (cap : z.length ≤ g) {v l : T}
    (nominal : v - total z ≤ serial 0 f - serial 0 p)
    (imbal : l ≤ skewSum a b p - skewSum a b f)
    (test : 0 < v-total (x.take g)+l) :
    duo a b p < duo a b f := by
  have h := group_identity a b e
  have u := worst_subset n ord sub cap
  grind

end TwoWorkers
