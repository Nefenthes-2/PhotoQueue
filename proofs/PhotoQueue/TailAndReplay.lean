/-
Потеря на общем продолжении и повторные решения.
Вектор отсортирован от ближайшего освобождения до самого позднего.
Пара задания хранит время доступности и полную длительность обработки.
W суммирует времена старта. При одинаковых заданиях разность W равна
разности сумм времени от приёма до готовности.
Теоремы для проверки — sharp, D_sound, interval_gain, replan, universal.
Lean 4.36.0, только Init. Единица времени произвольна.
-/
import Init
open Lean.Grind
namespace QueueTail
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

def ins (u : T) : V → V
  | [] => [u]
  | a :: xs => min u a :: ins (max u a) xs

def start (x : V) (j : Job) := max (x.headD 0) j.1
def step (x : V) (j : Job) : V :=
  match x with
  | [] => []
  | _ :: xs => ins (start x j + j.2) xs

def finish (x : V) : Jobs → V
  | [] => x
  | j :: js => finish (step x j) js

def W (x : V) : Jobs → T
  | [] => 0
  | j :: js => start x j + W (step x j) js

def gap : Nat → V → V → T
  | 0, _, _ => 0
  | k+1, a :: xs, b :: ys => max (b-a) (gap k xs ys)
  | _+1, _, _ => 0

def D (x y : V) : Nat → T
  | 0 => 0
  | h+1 => D x y h + gap (h+1) x y
@[simp] theorem ins_len (a : T) (x : V) : (ins a x).length = x.length + 1 := by
  induction x generalizing a with
  | nil => rfl
  | cons b xs ih => simp [ins, ih]

@[simp] theorem step_len (v : V) (j : Job) : (step v j).length = v.length := by
  cases v <;> simp [step]

@[simp] theorem finish_len (v : V) (l : Jobs) : (finish v l).length = v.length := by
  induction l generalizing v with
  | nil => rfl
  | cons j js ih => simp [finish, ih]

theorem ordered_ins (u : T) (xs : V) :
    (ins u xs).Perm (u::xs) := by
  induction xs generalizing u with
  | nil => exact List.Perm.refl _
  | cons a xs ih =>
    rw [ins]
    apply (List.Perm.cons _ (ih _)).trans
    cases (Std.le_total (a:=u) (b:=a)) with
    | inl h => rw [show min u a = u by grind, show max u a = a by grind]
    | inr h =>
      rw [show min u a = a by grind, show max u a = u by grind]
      exact List.Perm.swap _ _ _

def Sorted (x : V) := List.Pairwise (fun a b => a ≤ b) x

theorem ins_sorted (u : T) {xs : V} (hs : Sorted xs) : Sorted (ins u xs) := by
  induction xs generalizing u with
  | nil => simp [ins, Sorted]
  | cons a xs ih =>
    obtain ⟨hl,hr⟩ := List.pairwise_cons.mp hs
    rw [ins]
    refine List.pairwise_cons.mpr ⟨?_,ih _ hr⟩
    intro b hb
    have hm := (ordered_ins _ _).mem_iff.mp hb
    rcases List.mem_cons.mp hm with he|he
    · grind
    · have h := hl b he
      grind

theorem step_sorted {v : V} (s : Sorted v) (j : Job) : Sorted (step v j) := by
  cases v with
  | nil => exact s
  | cons a xs => exact ins_sorted _ (List.pairwise_cons.mp s).2

inductive Rel {α : Type} (R : α → α → Prop) : List α → List α → Prop where
  | nil : Rel R [] []
  | cons {x y : α} {xs ys} : R x y → Rel R xs ys → Rel R (x::xs) (y::ys)

theorem rel_len {α : Type} {R : α → α → Prop} {x y} (h : Rel R x y) :
    x.length = y.length := by
  induction h with
  | nil => rfl
  | cons _ _ ih => simp [ih]

abbrev VL := Rel (fun a b : T => a ≤ b)
abbrev JL := Rel (fun a b : Job => a.1 ≤ b.1 ∧ a.2 ≤ b.2)

theorem jl_refl (l : Jobs) : JL l l := by
  induction l with
  | nil => exact .nil
  | cons j js ih => exact .cons ⟨Std.le_refl _,Std.le_refl _⟩ ih

theorem jl_more {l r : Jobs} (h : JL l r) (s : Jobs) : JL (l++s) (r++s) := by
  induction h with
  | nil => exact jl_refl s
  | cons h _ ih => exact .cons h ih

theorem ins_mono {x y : V} (h : VL x y) {a b : T} (hab : a ≤ b) :
    VL (ins a x) (ins b y) := by
  induction h generalizing a b with
  | nil => exact .cons hab .nil
  | cons he _ ih =>
    simp only [ins]
    exact .cons (by grind) (ih (by grind))

theorem start_mono {x y : V} (h : VL x y) {j k : Job} (ha : j.1 ≤ k.1) :
    start x j ≤ start y k := by
  cases h <;> simp only [start, List.headD_cons, List.headD_nil] <;> grind

theorem step_mono {x y : V} (h : VL x y) {j k : Job}
    (ha : j.1 ≤ k.1) (hp : j.2 ≤ k.2) : VL (step x j) (step y k) := by
  have hh := start_mono h ha
  cases h with
  | nil => exact .nil
  | cons _ hs => exact ins_mono hs (OrderedAdd.add_le_add hh hp)

theorem W_mono {x y : V} (h : VL x y) {l r : Jobs} (p : JL l r) :
    W x l ≤ W y r := by
  induction p generalizing x y with
  | nil => exact Std.le_refl _
  | cons hj _ ih =>
    exact OrderedAdd.add_le_add (start_mono h hj.1) (ih (step_mono h hj.1 hj.2))

def ok (v : V) := Sorted v ∧ v ≠ [] ∧ ∀ u ∈ v, 0 ≤ u
def ready (l : Jobs) := ∀ j ∈ l, j.1 = 0 ∧ 0 ≤ j.2
theorem ins_id {a : T} {v : V} (hs : Sorted (a::v)) : ins a v = a::v := by
  induction v generalizing a with
  | nil => rfl
  | cons b vs ih =>
    obtain ⟨le,hh⟩ := List.pairwise_cons.mp hs
    have hab := le b (by simp)
    rw [ins, show min a b = a by grind, show max a b = b by grind, ih hh]

theorem val (x : V) : VL x x := by
  induction x with
  | nil => exact .nil
  | cons a xs ih => exact .cons (Std.le_refl _) ih

set_option maxHeartbeats 600000

/- Pack хранит сумму и максимум сдвигов начального отрезка вектора. -/
def copies (a : T) : Nat → T
  | 0 => 0
  | n+1 => a + copies a n

theorem copies_le {a b : T} (h : a ≤ b) (n : Nat) :
    copies a n ≤ copies b n := by
  induction n with
  | zero => exact Std.le_refl _
  | succ n ih => exact OrderedAdd.add_le_add h ih

inductive Pack : Nat → V → V → T → T → Prop
 | one {a b : T} {x y : V} : Pack 0 (a::x) (b::y) (b-a) (b-a)
 | more {a b s m : T} {x y : V} {n : Nat} (p : Pack n x y s m) :
     Pack (n+1) (a::x) (b::y) (b-a+s) (max (b-a) m)

theorem swap_top {a b u v s m : T} {x y : V} {n : Nat}
    (p : Pack n (max u a::x) (max v b::y) s m) :
    ∃ r d, Pack (n+1) (u::a::x) (v::b::y) r d ∧
      min v b - min u a + s ≤ r ∧ max (min v b - min u a) m ≤ d := by
  cases p with
  | one => exact ⟨_,_,.more .one, by grind, by grind⟩
  | more q => exact ⟨_,_,.more (.more q), by grind, by grind⟩

theorem pull_ins {x y : V} (hx : Sorted x) (le : x.length = y.length)
    {u v s m : T} {n : Nat} (p : Pack n (ins u x) (ins v y) s m) :
    (∃ r d, Pack n (u::x) (v::y) r d ∧ s ≤ r ∧ m ≤ d) ∨
    ((∃ z ∈ x, z < u) ∧ ∃ r d, Pack n x y r d ∧ s ≤ r ∧ m ≤ d) := by
  induction n generalizing x y u v s m with
  | zero =>
    cases x with
    | nil =>
      cases y with
      | nil =>
        simp only [ins] at p
        cases p
        exact .inl ⟨_,_,.one,Std.le_refl _,Std.le_refl _⟩
      | cons => simp at le
    | cons a xs =>
      cases y with
      | nil => simp at le
      | cons b ys =>
        simp only [ins] at p
        cases p
        by_cases small : u ≤ a
        · exact .inl ⟨_,_,.one,by grind,by grind⟩
        · exact .inr ⟨⟨a,by simp,by grind⟩,_,_,.one,by grind,by grind⟩
  | succ n ih =>
    cases x with
    | nil =>
      have ey : y = [] := by simpa using le.symm
      subst y
      simp only [ins] at p
      cases p with
      | more k => cases k
    | cons a xs =>
      cases y with
      | nil => simp at le
      | cons b ys =>
        obtain ⟨ha,hxs⟩ := List.pairwise_cons.mp hx
        simp only [List.length_cons] at le
        simp only [ins] at p
        cases p with
        | more k =>
          rcases ih hxs (by omega : xs.length = ys.length) k with ⟨r,d,h,hs,hm⟩ | ⟨⟨z,hz,hzu⟩,r,d,h,hs,hm⟩
          · obtain ⟨l,g,q,hs1,hm1⟩ := swap_top h
            exact .inl ⟨l,g,q,by grind,by grind⟩
          · have az := ha z hz
            exact .inr ⟨⟨a,by simp,by grind⟩,_,_,.more h,by grind,by grind⟩

/- Поднимаем оценку от следующего состояния к текущему. -/
def Follows (x y : V) : Jobs → Prop
 | [] => True
 | j::q => start y j - start x j ≤ y.headD 0 - x.headD 0 ∧
            Follows (step x j) (step y j) q

theorem ordered_follows {x y : V} (h : VL x y) (q : Jobs) : Follows x y q := by
  induction q generalizing x y with
  | nil => trivial
  | cons j q ih =>
    rw [Follows]
    refine ⟨?_,ih (step_mono h (Std.le_refl _) (Std.le_refl _))⟩
    cases h <;> simp only [start,List.headD_cons,List.headD_nil] <;> grind

def NN (x : V) := ∀ i ∈ x, 0 ≤ i
theorem nn_step {x : V} (hx : NN x) {j : Job} (hj : 0 ≤ j.2) : NN (step x j) := by
  cases x with
  | nil => exact hx
  | cons a xs =>
    have ha := hx a (by simp)
    intro k hk
    simp only [step,start,List.headD_cons] at hk
    rcases List.mem_cons.mp ((ordered_ins _ _).mem_iff.mp hk) with eq|hin
    · grind
    · exact hx k (by simp [hin])

theorem ready_follows {x y : V} {q : Jobs} (hx : NN x) (hy : NN y) (hq : ready q) :
    Follows x y q := by
  induction q generalizing x y with
  | nil => trivial
  | cons j q ih =>
    obtain ⟨rel,d⟩ := hq j (by simp)
    rw [Follows]
    refine ⟨?_,ih (nn_step hx d) (nn_step hy d) (fun i hi => hq i (by simp [hi]))⟩
    have a : 0 ≤ x.headD 0 := by
      cases x with
      | nil => exact Std.le_refl _
      | cons a t => exact hx a (by simp)
    have b : 0 ≤ y.headD 0 := by
      cases y with
      | nil => exact Std.le_refl _
      | cons b t => exact hy b (by simp)
    unfold start
    grind

theorem pack_raise {a b u v s m : T} {x y : V} {n : Nat}
    (p : Pack n (u::x) (v::y) s m) (e : v-u ≤ b-a) :
    ∃ r d, Pack n (a::x) (b::y) r d ∧ s ≤ r ∧ m ≤ d ∧ b-a ≤ d := by
  cases p with
  | one => exact ⟨_,_,.one,e,e,Std.le_refl _⟩
  | more h => exact ⟨_,_,.more h,by grind,by grind,by grind⟩

theorem upper_pack {x y : V} {q : Jobs} (hx : Sorted x) (ne : x ≠ []) (eq : x.length=y.length)
    (follow : Follows x y q) (nonempty : q ≠ []) :
    ∃ (n h : Nat) (s m : T), Pack n x y s m ∧ q.length = n+1+h ∧ W y q - W x q ≤ s + copies m h := by
  induction q generalizing x y with
  | nil => contradiction
  | cons j q ih =>
    rw [Follows] at follow
    obtain ⟨fd,ft⟩ := follow
    by_cases hq : q = []
    · subst q
      cases x with
      | nil => contradiction
      | cons a xs =>
        cases y with
        | nil => simp at eq
        | cons b ys =>
          refine ⟨0,0,_,_,.one,rfl,?_⟩
          simp only [W,copies,List.headD_cons] at *
          grind
    · have hnx : step x j ≠ [] := by
        intro z
        have h := step_len x j
        rw [z] at h
        exact ne (by simpa using h.symm)
      obtain ⟨n,h,s,m,p,len,bound⟩ := ih (step_sorted hx j) hnx (by simp [eq]) ft hq
      cases x with
      | nil => contradiction
      | cons a xs =>
        cases y with
        | nil => simp at eq
        | cons b ys =>
          simp only [List.headD_cons] at fd
          simp only [step] at p
          simp only [List.length_cons] at eq
          rcases pull_ins (List.pairwise_cons.mp hx).2 (by omega : xs.length = ys.length) p with
            ⟨r,d,hp,hs,hm⟩ | ⟨_,r,d,hp,hs,hm⟩
          · obtain ⟨r',d',p',hs',hm',hd⟩ := pack_raise (a:=a) (b:=b) hp (by grind)
            have cm := copies_le (show m ≤ d' by grind) h
            refine ⟨n,h+1,r',d',p',?_,?_⟩
            · simp only [List.length_cons]; omega
            · rw [W,W,copies]; grind
          · have cm := copies_le (show m ≤ max (b-a) d by grind) h
            refine ⟨n+1,h,_,_,.more hp,?_,?_⟩
            · simp only [List.length_cons]; omega
            · rw [W,W]; grind

/- Ray хранит сумму сдвигов первых k позиций и последний из этих сдвигов. -/
inductive Ray : Nat → V → V → T → T → Prop
 | one {a b : T} {x y : V} : Ray 0 (a::x) (b::y) (b-a) (b-a)
 | more {a b s m : T} {x y : V} {n : Nat} (p : Ray n x y s m) :
     Ray (n+1) (a::x) (b::y) (b-a+s) m

theorem copies_add (d : T) (n h : Nat) :
    copies d (n+h) = copies d n + copies d h := by
  induction h with
  | zero => simp only [copies,Nat.add_zero]; grind
  | succ h ih => rw [Nat.add_succ,copies,ih]; simp only [copies]; grind

theorem pack_sum {x y : V} {n : Nat} {s m : T} (p : Pack n x y s m) :
    s ≤ copies m (n+1) := by
  induction p with
  | one => simp only [copies]; grind
  | @more a b s m x y n tail ih =>
    have c := copies_le (high (b-a) m).2 (n+1)
    rw [copies]
    grind

theorem pack_choose {x y : V} {n : Nat} {s m : T} (p : Pack n x y s m) (h : Nat) :
    ∃ (k j : Nat) (r d : T), Ray k x y r d ∧ k+j = n+h ∧ s+copies m h ≤ r+copies d j := by
  induction p with
  | one => exact ⟨0,h,_,_,.one,rfl,Std.le_refl _⟩
  | @more a b s m x y n tail ih =>
    cases Std.le_total (a:=b-a) (b:=m) with
    | inl ha =>
      obtain ⟨k,j,r,d,hk,eq,hb⟩ := ih
      refine ⟨k+1,j,_,_,.more hk, by omega, ?_⟩
      rw [show max (b-a) m = m by grind]
      grind
    | inr ha =>
      refine ⟨0,n+1+h,_,_,.one,by omega,?_⟩
      have hh := pack_sum tail
      have cm := copies_le ha (n+1)
      rw [show max (b-a) m = b-a by grind, copies_add (b-a) (n+1) h]
      grind

def cutoff (online : Bool) (a : T) : T := if online then a else 0
def roof (online : Bool) (x y : V) := List.zipWith (fun a b => max b (cutoff online a)) x y

theorem roof_online {x y : V} (he : x.length = y.length) :
    VL x (roof true x y) ∧ VL y (roof true x y) := by
  induction x generalizing y with
  | nil => cases y with
    | nil => exact ⟨.nil,.nil⟩
    | cons => simp at he
  | cons a xs ih =>
    cases y with
    | nil => simp at he
    | cons b ys =>
      have h := ih (y:=ys) (by simpa using he)
      exact ⟨.cons (high b a).2 h.1,.cons (high b a).1 h.2⟩

theorem roof_ready {x y : V} (he : x.length = y.length) (hy : NN y) : roof false x y = y := by
  induction x generalizing y with
  | nil => cases y <;> simp_all [roof]
  | cons a xs ih =>
    cases y with
    | nil => simp at he
    | cons b ys =>
      have h := ih (y:=ys) (by simpa using he) (fun i hi => hy i (by simp [hi]))
      have hb := hy b (by simp)
      change max b 0 :: roof false xs ys = b::ys
      rw [h,show max b 0 = b by grind]

theorem upper_ray {x y : V} (hx : ok x) (hy : ok y) (eq : x.length=y.length)
    {q : Jobs} (nonempty : q ≠ []) (online : Bool) (mode : online = false → ready q) :
    ∃ (n h : Nat) (s d : T), Ray n x (roof online x y) s d ∧
       q.length = n+1+h ∧ W y q - W x q ≤ s + copies d h := by
  have hh : Follows x (roof online x y) q ∧ W y q ≤ W (roof online x y) q ∧
      x.length = (roof online x y).length := by
    cases online with
    | false =>
      rw [roof_ready eq hy.2.2]
      exact ⟨ready_follows hx.2.2 hy.2.2 (mode rfl),Std.le_refl _,eq⟩
    | true =>
      obtain ⟨fx,fy⟩ := roof_online eq
      exact ⟨ordered_follows fx _,W_mono fy (jl_refl _),rel_len fx⟩
  obtain ⟨f,w,e⟩ := hh
  obtain ⟨n,h,s,m,p,len,b⟩ := upper_pack hx.1 hx.2.1 e f nonempty
  obtain ⟨k,j,r,d,hk,ek,t⟩ := pack_choose p h
  exact ⟨k,j,r,d,hk,by omega,by grind⟩

/- Вспомогательные леммы для построения продолжения с точным равенством. -/
theorem ins_end {v : T} {x : V} (h : ∀ a ∈ x, a ≤ v) : ins v x = x ++ [v] := by
  induction x with
  | nil => rfl
  | cons a xs ih =>
    have ha := h a (by simp)
    rw [ins, show min v a = a by grind, show max v a = v by grind,
      ih (fun i hi => h i (by simp [hi]))]
    rfl

theorem upper_list (xs : V) : ∃ c : T, 0 ≤ c ∧ ∀ z ∈ xs, z ≤ c := by
  induction xs with
  | nil => exact ⟨0,Std.le_refl _,by simp⟩
  | cons x xs ih =>
    obtain ⟨v,hv,h⟩ := ih
    refine ⟨max x v,by grind,?_⟩
    intro z hz
    rcases List.mem_cons.mp hz with rfl|hin
    · exact (high _ _).1
    · exact Std.le_trans (h z hin) (high _ _).2

def zeros (r : T) : Nat → Jobs
 | 0 => []
 | n+1 => (r,0) :: zeros r n

theorem ze (r : T) (n : Nat) :
    (zeros r n).length = n ∧ (∀ j ∈ zeros r n, j = (r,0)) ∧
    (zeros r n).Pairwise (fun i j => i.1 ≤ j.1) := by
  induction n with
  | zero => simp [zeros]
  | succ n ih =>
    rw [zeros,List.pairwise_cons]
    refine ⟨by simp [ih.1], ?_,?_,ih.2.2⟩
    · intro j hj
      rcases List.mem_cons.mp hj with eq|hin
      · exact eq
      · exact ih.2.1 j hin
    · intro j hj
      rw [ih.2.1 j hj]
      exact Std.le_refl _

theorem zeros_cost (r : T) (n : Nat) {a : T} {xs : V} (hx : Sorted (a::xs)) :
    W (a::xs) (zeros r n) = copies (max a r) n := by
  induction n generalizing a xs with
  | zero => rfl
  | succ n ih =>
    have ne : ins (max a r) xs ≠ [] := by cases xs <;> simp [ins]
    have hs := ins_sorted (max a r) (List.pairwise_cons.mp hx).2
    have hh : max ((ins (max a r) xs).headD 0) r = max a r := by
      cases xs with
      | nil => simp only [ins,List.headD_cons]; grind
      | cons x ys =>
        have ax := (List.pairwise_cons.mp hx).1 x (by simp)
        simp only [ins,List.headD_cons]; grind
    simp only [zeros,W,step,start,List.headD_cons,show max a r + 0 = max a r by grind,copies]
    cases he : ins (max a r) xs with
    | nil => contradiction
    | cons b ys =>
      rw [he] at hs hh
      simp only [List.headD_cons] at hh
      rw [ih hs,hh]

theorem copy_diff (a b : T) (n : Nat) : copies b n - copies a n = copies (b-a) n := by
  induction n with
  | zero => simp only [copies]; grind
  | succ n ih => simp only [copies]; grind

theorem Ray.append {n : Nat} {s d : T} {x y : V} (h : Ray n x y s d) (u v : T) :
    Ray n (x++[u]) (y++[v]) s d := by
  induction h with
  | one => exact .one
  | more _ ih => exact .more ih

theorem roof_append (o : Bool) {xs ys : V} (he : xs.length = ys.length) (u v : T) :
    roof o (xs++[u]) (ys++[v]) = roof o xs ys ++ [max v (cutoff o u)] := by
  induction xs generalizing ys with
  | nil => cases ys <;> simp_all [roof]
  | cons a xs ih =>
    cases ys with
    | nil => simp at he
    | cons b ys =>
      have h := ih (ys:=ys) (by simpa using he)
      change max b (cutoff o a) :: roof o (xs++[u]) (ys++[v]) = max b (cutoff o a) :: (roof o xs ys ++ _)
      rw [h]

theorem nn_cons {a : T} {x : V} (hx : ok (a::x)) : 0 ≤ a := hx.2.2 a (by simp)

theorem ok_step {x : V} (hx : ok x) {j : Job} (hp : 0 ≤ j.2) : ok (step x j) := by
  refine ⟨step_sorted hx.1 _,?_,nn_step hx.2.2 hp⟩
  intro h
  have he := step_len x j
  rw [h] at he
  exact hx.2.1 (by simpa using he.symm)

theorem cutoff_le (o : Bool) {a : T} (ha : 0 ≤ a) : cutoff o a ≤ a ∧ 0 ≤ cutoff o a := by
  cases o <;> simp only [cutoff] <;> grind

/- При online = false все доступны сразу. В режиме true допускаются будущие поступления. -/
def Legal (o : Bool) (startAt : T) (q : Jobs) : Prop :=
  q.Pairwise (fun i j => i.1 ≤ j.1) ∧
  ∀ j ∈ q, 0 ≤ j.2 ∧ startAt ≤ j.1 ∧ (o = false → j.1 = 0)

theorem realize_ray (o : Bool) (h : Nat) {n : Nat} {s d : T}
    {x y : V} (hx : ok x) (hy : ok y) (eq : x.length=y.length)
    (plan : Ray n x (roof o x y) s d) :
    ∃ q : Jobs, q.length = n+1+h ∧ Legal o (cutoff o (x.headD 0)) q ∧
      W y q - W x q = s+copies d h := by
  induction n generalizing x y s d with
  | zero =>
    cases x with
    | nil => exact False.elim (hx.2.1 rfl)
    | cons a xs =>
      cases y with
      | nil => simp at eq
      | cons b ys =>
        change Ray 0 (a::xs) (max b (cutoff o a)::roof o xs ys) s d at plan
        cases plan
        have ha := nn_cons hx
        have hh := (cutoff_le o ha).1
        obtain ⟨len,all,order⟩ := ze (cutoff o a) (h+1)
        refine ⟨zeros (cutoff o a) (h+1),by omega,⟨order,?_⟩,?_⟩
        · intro j hj
          rw [all _ hj]
          exact ⟨Std.le_refl _, Std.le_refl _, by intro k; subst o; rfl⟩
        · rw [zeros_cost _ _ hy.1,zeros_cost _ _ hx.1,copy_diff,copies,show max a (cutoff o a) = a by grind]
  | succ n ih =>
    cases x with
    | nil => exact False.elim (hx.2.1 rfl)
    | cons a xs =>
      cases y with
      | nil => simp at eq
      | cons b ys =>
        change Ray (n+1) (a::xs) (max b (cutoff o a)::roof o xs ys) s d at plan
        cases plan with
        | more tail =>
          have ha := nn_cons hx
          have hb := nn_cons hy
          obtain ⟨cut,nn⟩ := cutoff_le o ha
          obtain ⟨z,hz,large⟩ := upper_list (xs++ys)
          let r := cutoff o a
          let j : Job := (r,z)
          have amax : max a r = a := by unfold r; grind
          have xeq : step (a::xs) j = xs++[a+z] := by
            simp only [step,start,List.headD_cons, j,amax]
            exact ins_end (fun i hi => by have hi' := large i (by simp [hi]); grind)
          have yeq : step (b::ys) j = ys++[max b r+z] := by
            simp only [step,start,List.headD_cons, j]
            exact ins_end (fun i hi => by have hi' := large i (by simp [hi]); grind)
          have e : xs.length=ys.length := by simpa using eq
          have e' : (step (a::xs) j).length = (step (b::ys) j).length := by simp [eq]
          have tc := tail.append (a+z) (max (max b r+z) (cutoff o (a+z)))
          rw [← roof_append o e, ← xeq, ← yeq] at tc
          obtain ⟨q,len,⟨ord,all⟩,cost⟩ :=
            ih (ok_step hx (j:=j) hz) (ok_step hy (j:=j) hz) e' tc
          have early : r ≤ cutoff o ((step (a::xs) j).headD 0) := by
            rw [xeq]
            have h1 : a ≤ (xs++[a+z]).headD 0 := by
              cases xs with
              | nil => simp only [List.nil_append,List.headD_cons]; grind
              | cons g gs => exact (List.pairwise_cons.mp hx.1).1 g (by simp)
            unfold r
            cases o <;> simp only [cutoff] <;> grind
          refine ⟨j::q, by simp only [List.length_cons]; omega, ⟨?_,?_⟩, ?_⟩
          · exact List.pairwise_cons.mpr ⟨fun i hi => Std.le_trans early (all i hi).2.1,ord⟩
          · intro i hi
            rcases List.mem_cons.mp hi with rfl|hin
            · exact ⟨hz, Std.le_refl _, by intro f; subst o; rfl⟩
            · exact ⟨(all i hin).1,Std.le_trans early (all i hin).2.1,(all i hin).2.2⟩
          · have sj : start (a::xs) j = a := amax
            have sk : start (b::ys) j = max b (cutoff o a) := rfl
            rw [W,W,sj,sk]
            grind

/- Formula означает, что каждая из конечного числа величин в максимуме не больше C. -/
def Formula (o : Bool) (x y : V) (H : Nat) (C : T) : Prop :=
  ∀ (n h : Nat) (s d : T), Ray n x (roof o x y) s d → H = n+1+h → s + copies d h ≤ C

theorem sharp {x y : V} (hx : ok x) (hy : ok y) (eq : x.length=y.length)
    (o : Bool) {H : Nat} (pos : H>0) (C : T) :
    Formula o x y H C ↔
      ∀ q : Jobs, q.length = H → q.Pairwise (fun i j => i.1 ≤ j.1) →
        (∀ j ∈ q, 0 ≤ j.1 ∧ 0 ≤ j.2) →
        (o = false → ready q) → W y q - W x q ≤ C := by
  constructor
  · intro test q len _ _ readyQ
    have ne : q ≠ [] := by intro h; subst q; simp at len; omega
    obtain ⟨n,h,s,d,r,l,u⟩ := upper_ray hx hy eq ne o readyQ
    exact Std.le_trans u (test n h s d r (len.symm.trans l))
  · intro hf n h s d plan len
    obtain ⟨q,l,⟨ord,all⟩,e⟩ := realize_ray o h hx hy eq plan
    have nh : 0 ≤ x.headD 0 := by
      cases x with
      | nil => exact Std.le_refl _
      | cons a xs => exact nn_cons hx
    have hq : ∀ j ∈ q, 0 ≤ j.1 ∧ 0 ≤ j.2 := by
      intro j hj
      exact ⟨Std.le_trans (cutoff_le o nh).2 (all j hj).2.1,(all j hj).1⟩
    rw [← e]
    exact hf q (l.trans len.symm) ord hq (fun ho i hi => ⟨(all i hi).2.2 ho,(all i hi).1⟩)

theorem example_13 :
    D ([0,20,30] : List Int) [4,7,39] 3 = 17 ∧
    W ([4,7,39] : List Int) [(0,60),(20,60),(30,1)] -
    W ([0,20,30] : List Int) [(0,60),(20,60),(30,1)] = 13 ∧
    W ([4,7,39] : List Int) [(0,1),(0,1),(0,1)] -
    W ([0,20,30] : List Int) [(0,1),(0,1),(0,1)] = 12 := by decide

/- Старая оценка D получается, если оценивать каждую позицию независимо. -/
theorem D_head {x y : V} {a b d : T}
    (hd : d ≤ max (b-a) 0) (k : Nat) :
    copies d k ≤ D (a::x) (b::y) k := by
   induction k with
   | zero => exact Std.le_refl _
   | succ k ih =>
     have nn : 0 ≤ gap k x y := by
       clear ih
       induction k generalizing x y with
       | zero => exact Std.le_refl _
       | succ k ih =>
         cases x with
         | nil => exact Std.le_refl _
         | cons f xs =>
           cases y with
           | nil => exact Std.le_refl _
           | cons g ys =>
             have h := ih (x:=xs) (y:=ys)
             rw [gap]
             grind
     rw [copies, D, gap]
     grind

theorem D_more {x y : V} {a b d : T}
    (hd : d ≤ max (b-a) 0) (k : Nat) :
    d + D x y k ≤ D (a::x) (b::y) (k+1) := by
   induction k with
   | zero => simp only [D,gap]; grind
   | succ k ih =>
     have e : D x y (k+1) = D x y k + gap (k+1) x y := by rw [D]
     have f : D (a::x) (b::y) (k+1+1) = D (a::x) (b::y) (k+1) + max (b-a) (gap (k+1) x y) := by rw [D, gap]
     rw [e,f]
     grind

theorem ray_D {n : Nat} {s d : T} (o : Bool) {x y : V}
    (hx : NN x) (hy : NN y) (r : Ray n x (roof o x y) s d) (h : Nat) :
    s + copies d h ≤ D x y (n+1+h) := by
   induction n generalizing x y s d with
   | zero =>
     cases x with
     | nil => cases r
     | cons a xs =>
       cases y with
       | nil => cases r
       | cons b ys =>
         change Ray _ (a::xs) (max b (cutoff o a)::roof o xs ys) _ _ at r
         cases r
         have ha := hx a (by simp)
         have hb := hy b (by simp)
         have m : max b (cutoff o a)-a ≤ max (b-a) 0 := by
           cases o <;> simp only [cutoff] <;> grind
         rw [show 0+1+h=h+1 by omega, ← copies]
         exact D_head m _
   | succ n ih =>
     cases x with
     | nil => cases r
     | cons a xs =>
       cases y with
       | nil => cases r
       | cons b ys =>
         change Ray _ (a::xs) (max b (cutoff o a)::roof o xs ys) _ _ at r
         cases r with
         | more rr =>
           have ha := hx a (by simp)
           have hb := hy b (by simp)
           have m : max b (cutoff o a)-a ≤ max (b-a) 0 := by
             cases o <;> simp only [cutoff] <;> grind
           have h1 := ih (x:=xs) (y:=ys) (fun u hu => hx u (by simp [hu])) (fun u hu => hy u (by simp [hu])) rr
           have h2 := D_more (x:=xs) (y:=ys) m (n+1+h)
           rw [show n+1+1+h=n+1+h+1 by omega]
           grind

theorem D_sound {x y : V} (hx : ok x) (hy : ok y) (eq : x.length=y.length) (q : Jobs) :
    W y q - W x q ≤ D x y q.length := by
  by_cases ne : q=[]
  · subst q; simp only [W,List.length_nil,D]; grind
  obtain ⟨n,h,s,d,r,l,u⟩ := upper_ray hx hy eq ne true (by simp)
  rw [l]
  exact Std.le_trans u (ray_D true hx.2.2 hy.2.2 r h)

/- Сохраняем остаток принятого плана. Job хранит поступление и длительность.
   Идентификаторы не входят в сумму. В приложении перестановка делается по ID. -/
inductive Replan : V → Jobs → Jobs → T → Prop
 | done (x : V) : Replan x [] [] 0
 | send {x : V} {f q a : Jobs} {j : Job} {g h : T}
     (same : (j::q).Perm f)
     (saving : g ≤ W x f - W x (j::q))
     (rest : Replan (step x j) q a h) :
     Replan x f (j::a) (g+h)

theorem replan {x : V} {f a : Jobs} {g : T} (r : Replan x f a g) :
    a.Perm f ∧ g ≤ W x f - W x a := by
   induction r with
   | done => exact ⟨List.Perm.refl _, by grind⟩
   | send same saving rest ih =>
     refine ⟨(List.Perm.cons _ ih.1).trans same, ?_⟩
     rw [W] at saving
     rw [W]
     grind

theorem W_append (x : V) (p q : Jobs) :
    W x (p++q) = W x p + W (finish x p) q := by
   induction p generalizing x with
   | nil => simp only [W,List.nil_append,finish]; grind
   | cons j p ih =>
      rw [List.cons_append,W,W,finish,ih]
      grind

theorem interval_gain {x lo hi : V} {f p fl pu q : Jobs} {C : T}
    (xl : VL lo x) (xu : VL x hi) (l : JL fl f) (u : JL p pu)
    (tail : W (finish hi pu) q - W (finish lo fl) q ≤ C) :
    W lo fl - W hi pu - C ≤ W x (f++q) - W x (p++q) := by
   have h1 := W_mono xl (jl_more l q)
   have h2 := W_mono xu (jl_more u q)
   rw [W_append] at h1
   rw [W_append hi pu q] at h2
   grind

theorem interval_D {x lo hi : V} {f p fl pu q : Jobs}
    (xl : VL lo x) (xu : VL x hi) (l : JL fl f) (u : JL p pu)
    (low : ok (finish lo fl)) (high : ok (finish hi pu)) :
    W lo fl - W hi pu - D (finish lo fl) (finish hi pu) q.length ≤
      W x (f++q) - W x (p++q) := by
   have len := (rel_len xl).trans (rel_len xu)
   exact interval_gain xl xu l u (D_sound low high (by simp [len]) q)

theorem rollback_counter :
    W ([0,1] : List Int) [(0,2),(0,1),(0,5),(0,3),(0,4)] = 10 ∧
    W ([0,1] : List Int) [(0,1),(0,2),(0,3),(0,4),(0,5)] = 9 ∧
    W ([0,1] : List Int) [(0,1),(0,2),(0,5),(0,3),(0,4)] = 11 := by decide

/-
  Неограниченный горизонт. Нужна архимедовость по отношению к конечным
  суммам. Для целочисленного времени она выводится ниже.
-/
def CanGrow (α : Type) [IntModule α] [LE α] [LT α] :=
  ∀ d : α, 0 < d → ∀ c : α, ∃ n : Nat, c < copies d n

theorem integer_grows : CanGrow Int := by
   intro d hd c
   have le : ∀ n : Nat, (n:Int) ≤ copies d n := by
     intro n
     induction n with
     | zero => simp [copies]
     | succ n ih => rw [copies]; omega
   refine ⟨c.toNat+1, ?_⟩
   have h := le (c.toNat+1)
   omega

theorem positive_ray {x y : V} (len : x.length=y.length) (bad : ¬ VL y x) :
    ∃ (n : Nat) (s d : T), Ray n x y s d ∧ 0 < d := by
  induction x generalizing y with
  | nil =>
    cases y with
    | nil => exact False.elim (bad .nil)
    | cons => simp at len
  | cons a xs ih =>
    match y with
    | [] => simp at len
    | b::ys =>
      by_cases good : b ≤ a
      · have tail : ¬ VL ys xs := fun h => bad (.cons good h)
        obtain ⟨n,s,d,r,h⟩ := ih (by simpa using len) tail
        exact ⟨n+1,_,d,.more r,h⟩
      · exact ⟨0,_,_,.one,by grind⟩

theorem all_horizons {x y : V} (grow : CanGrow T)
    (hx : ok x) (hy : ok y) (len : x.length=y.length) {C : T} (nc : 0 ≤ C) :
    (∀ q : Jobs, ready q → W y q - W x q ≤ C) ↔ VL y x := by
  constructor
  · intro test
    apply Classical.byContradiction
    intro bad
    obtain ⟨n,s,d,r,hd⟩ := positive_ray len bad
    obtain ⟨h,hh⟩ := grow d hd (C-s)
    have rr : Ray n x (roof false x y) s d := by rw [roof_ready len hy.2.2]; exact r
    obtain ⟨q,_,⟨_,hq⟩,eq⟩ := realize_ray false h hx hy len rr
    have rd : ready q := fun j hj => ⟨(hq j hj).2.2 rfl,(hq j hj).1⟩
    have comp := test q rd
    grind
  · intro h q _
    have c := W_mono h (jl_refl q)
    grind

def loadSum : V → T
  | [] => 0
  | a::xs => a+loadSum xs

theorem load_ins (z : T) (x : V) :
    loadSum (ins z x) = z + loadSum x := by
  induction x generalizing z with
  | nil => rfl
  | cons t xs ih => rw [ins,loadSum,loadSum,ih]; grind

theorem total_le {x y : V} (h : VL y x) :
    loadSum y ≤ loadSum x ∧ (loadSum y = loadSum x → y=x) := by
  induction h with
  | nil => exact ⟨Std.le_refl _,fun _ => rfl⟩
  | @cons a b xs ys he _ ih =>
    constructor
    · exact OrderedAdd.add_le_add he ih.1
    · intro eq
      rw [loadSum,loadSum] at eq
      have e : a=b := by grind
      have e' := ih.2 (by grind)
      rw [e,e']

def workSum : Jobs → T
 | [] => 0
 | j::q => j.2 + workSum q

theorem work_perm {p q : Jobs} (h : p.Perm q) : workSum p = workSum q := by
   induction h with
   | nil => rfl
   | cons j h ih => rw [workSum,workSum,ih]
   | swap => simp only [workSum]; grind
   | trans _ _ ih ih' => exact ih.trans ih'

theorem ready_load {v : V} (hv : ok v) {p : Jobs} (rd : ready p) :
    loadSum (finish v p) = loadSum v + workSum p := by
  induction p generalizing v with
  | nil => simp only [finish,workSum]; grind
  | cons j q ih =>
    have h := rd j (by simp)
    rw [finish,ih (ok_step hv h.2) (fun u hu => rd _ (by simp [hu])),workSum]
    cases v with
    | nil => exact False.elim (hv.2.1 rfl)
    | cons a xs =>
      have nn := nn_cons hv
      simp only [step,start,List.headD_cons,load_ins,loadSum]
      grind

theorem ready_ok {v : V} (hv : ok v) {p : Jobs} (rd : ready p) :
    ok (finish v p) := by
  induction p generalizing v with
  | nil => exact hv
  | cons j q ih =>
    exact ih (ok_step hv (rd _ (by simp)).2) (fun u hu => rd _ (by simp [hu]))

theorem universal {v : V} (grow : CanGrow T) (hv : ok v)
    {f p : Jobs} (rf : ready f) (rp : ready p) (perm : p.Perm f) :
    (∀ q : Jobs, ready q → W v (p++q) ≤ W v (f++q)) ↔
      W v p ≤ W v f ∧ finish v p = finish v f := by
   constructor
   · intro h
     have initial : W v p ≤ W v f := by simpa using h [] (by simp [ready])
     have le := (all_horizons grow (ready_ok hv rf) (ready_ok hv rp) (by simp)
        (C:=W v f - W v p) (by grind)).mp (by
          intro q r
          have cmp := h q r
          rw [W_append,W_append] at cmp
          grind)
     refine ⟨initial,(total_le le).2 ?_⟩
     rw [ready_load hv rf,ready_load hv rp,work_perm perm]
   · rintro ⟨initial,same⟩ q _
     rw [W_append,W_append,same]
     exact OrderedAdd.add_le_add initial (Std.le_refl _)

theorem unlimited_example :
    W ([0,8] : List Int) [(0,2),(0,5)] = 2 ∧
    W ([0,8] : List Int) [(0,5),(0,2)] = 5 ∧
    finish ([0,8] : List Int) [(0,2),(0,5)] = finish [0,8] [(0,5),(0,2)] := by decide

end QueueTail
